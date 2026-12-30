import { useCallback, useState } from 'react';
import usePortalAction from '../../usePortalAction';

interface Change {
  shareId: string;
  allowed: boolean;

  // The list it was pressed on: once the server's next one is in, that says what's so.
  list: unknown;
}

// Who may download from the media server. A switch shows what was pressed until the server's own answer is in: refused,
// it goes back and notice says why. list: what the server said last; reload reads it again after each change.
function useDownloads(list: unknown, reload: () => void) {
  const [change, setChange] = useState<Change>();
  const [isForEveryone, setIsForEveryone] = useState(false);
  const onDone = useCallback(
    (isDone: boolean) => {
      if (!isDone) {
        setChange(undefined);
      }

      reload();
    },
    [reload]
  );
  const { act, isBusy, outcome } = usePortalAction(onDone);

  const setAllowed = useCallback(
    (shareId: string, allowed: boolean) => {
      setIsForEveryone(false);
      setChange({ shareId, allowed, list });
      act(`server-users/${shareId}/downloads`, { allowed });
    },
    [act, list]
  );
  const turnOffForEveryone = useCallback(() => {
    setIsForEveryone(true);
    act('server-users/downloads/turn-off');
  }, [act]);

  return {
    change: change?.list === list ? change : undefined,
    isBusy,
    setAllowed,
    turnOffForEveryone,

    // One switch turned shows for itself; how many were turned off for everyone, or why something wasn't, is said.
    notice: isBusy || (outcome?.isDone && !isForEveryone) ? undefined : outcome,
  };
}

export type Downloads = ReturnType<typeof useDownloads>;

export default useDownloads;
