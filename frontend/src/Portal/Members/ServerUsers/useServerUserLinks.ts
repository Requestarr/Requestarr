import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { SelectDispatch, useSelect } from 'App/SelectContext';
import { callApi } from 'Settings/Requestarr/requestarrApi';
import translate from 'Utilities/String/translate';
import { plainText } from '../../portalText';
import { Row } from './ServerUsersTable';

interface LinkAnswer {
  done: number;
  total: number;
  failed: { id: number; message: string }[];
}

// What the admin sees after linking: how many were linked, and why any weren't.
export interface LinkOutcome {
  isDone: boolean;
  message: string;
}

function tick(selectDispatch: SelectDispatch, id: number, isSelected: boolean) {
  selectDispatch({ type: 'toggleSelected', id, isSelected, shiftKey: false });
}

// What the admin reads after linking, besides why any failed.
function doneText(count: number) {
  if (count === 0) {
    return [];
  }

  return [
    count === 1
      ? translate('PortalLinkedAccount')
      : translate('PortalLinkedAccounts', { count }),
  ];
}

// The member picked for each row: the suggestion until the admin picks another. Only a suggestion with the same name
// starts ticked: a close one is a guess to check first, and who the server's owner is, the admin always says. Picking a
// member ticks the row, and a member picked on one row leaves any other, so linking never links one member twice. The
// page starts afresh when the list itself changes.
export function usePicks(rows: Row[]) {
  const [overrides, setOverrides] = useState<Record<number, number | null>>({});
  const [, selectDispatch] = useSelect();
  const picks = useMemo(
    () =>
      Object.fromEntries(
        rows.map((r) => [
          r.id,
          r.id in overrides ? overrides[r.id] : r.memberId,
        ])
      ),
    [rows, overrides]
  );
  const tickedFor = useRef<Row[] | null>(null);

  // Once: refreshed to the same list, the admin's ticks stay.
  useEffect(() => {
    if (tickedFor.current === null) {
      tickedFor.current = rows;
      rows.forEach(({ id, match, ownsServer }) =>
        tick(selectDispatch, id, match === 'same' && !ownsServer)
      );
    }
  }, [rows, selectDispatch]);

  const onPick = useCallback(
    (rowId: number, memberId: number | null) => {
      const cleared = rows
        .filter(
          (r) => r.id !== rowId && memberId !== null && picks[r.id] === memberId
        )
        .map((r) => r.id);
      setOverrides((current) => ({
        ...current,
        ...Object.fromEntries(cleared.map((id) => [id, null])),
        [rowId]: memberId,
      }));
      cleared.forEach((id) => tick(selectDispatch, id, false));
      tick(selectDispatch, rowId, memberId !== null);
    },
    [rows, picks, selectDispatch]
  );

  return { picks, onPick };
}

// Links the ticked rows with a member; never an invite (the server already shares with them).
export function useLink(onLinked: () => void) {
  const [isLinking, setIsLinking] = useState(false);
  const [outcome, setOutcome] = useState<LinkOutcome>();
  const link = useCallback(
    (
      links: { memberId: number; username: string }[],
      names: Map<number, string>
    ) => {
      setIsLinking(true);
      callApi<LinkAnswer>('/portal/server-users/link', 'POST', links).then(
        (answer) => {
          setIsLinking(false);
          const failed = answer.failed.map(
            (f) => `${names.get(f.id)}: ${f.message}`
          );
          setOutcome({
            isDone: failed.length === 0,
            message: plainText([...doneText(answer.done), ...failed].join(' ')),
          });
          onLinked();
        },
        (failure: Error) => {
          setIsLinking(false);
          setOutcome({ isDone: false, message: failure.message });
        }
      );
    },
    [onLinked]
  );

  const clearOutcome = useCallback(() => setOutcome(undefined), []);

  return { isLinking, outcome, link, clearOutcome };
}
