import { useCallback, useEffect, useState } from 'react';
import { useSelect } from 'App/SelectContext';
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

// The member picked for each row, starting from the suggestions, with the suggested rows ticked; a member picked on one
// row leaves any other, so linking never links one member twice.
export function usePicks(rows: Row[]) {
  const [picks, setPicks] = useState<Record<number, number | null>>({});
  const [, selectDispatch] = useSelect();

  useEffect(() => {
    setPicks(Object.fromEntries(rows.map((r) => [r.id, r.memberId])));
    selectDispatch({ type: 'unselectAll' });
    rows
      .filter((r) => r.memberId !== null)
      .forEach(({ id }) =>
        selectDispatch({ type: 'toggleSelected', id, isSelected: true, shiftKey: false })
      );
  }, [rows, selectDispatch]);

  const onPick = useCallback(
    (rowId: number, memberId: number | null) => {
      setPicks((current) => {
        const next = { ...current, [rowId]: memberId };
        Object.keys(next)
          .map(Number)
          .filter((id) => id !== rowId && memberId !== null && next[id] === memberId)
          .forEach((id) => {
            next[id] = null;
            selectDispatch({ type: 'toggleSelected', id, isSelected: false, shiftKey: false });
          });

        return next;
      });
      selectDispatch({ type: 'toggleSelected', id: rowId, isSelected: memberId !== null, shiftKey: false });
    },
    [selectDispatch]
  );

  return { picks, onPick };
}

// Links the ticked rows with a member; never an invite (the server already shares with them).
export function useLink(onLinked: () => void) {
  const [isLinking, setIsLinking] = useState(false);
  const [outcome, setOutcome] = useState<LinkOutcome>();
  const link = useCallback(
    (links: { memberId: number; username: string }[], names: Map<number, string>) => {
      setIsLinking(true);
      callApi<LinkAnswer>('/portal/server-users/link', 'POST', links).then(
        (answer) => {
          setIsLinking(false);
          const failed = answer.failed.map((f) => `${names.get(f.id)}: ${f.message}`);
          setOutcome({
            isDone: failed.length === 0,
            message: [translate('PortalLinkedCount', { count: answer.done }), ...failed].join(' '),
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
