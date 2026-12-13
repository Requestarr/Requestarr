import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { SelectDispatch, useSelect } from 'App/SelectContext';
import { callApi } from 'Settings/Requestarr/requestarrApi';
import translate from 'Utilities/String/translate';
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

// The member picked for each row: the suggestion until the admin picks another. A row is ticked while it has a member;
// a member picked on one row leaves any other, so linking never links one member twice. The page starts afresh when
// the list itself changes.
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

  // Opened, or listing others: the ticks follow the picks. Refreshed to the same list, the admin's ticks stay.
  useEffect(() => {
    if (tickedFor.current === null) {
      tickedFor.current = rows;
      rows.forEach(({ id }) => tick(selectDispatch, id, picks[id] != null));
    }
  }, [rows, picks, selectDispatch]);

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
            message: [
              translate('PortalLinkedCount', { count: answer.done }),
              ...failed,
            ].join(' '),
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

  return { isLinking, outcome, link };
}
