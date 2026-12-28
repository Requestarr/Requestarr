import { MouseEvent, useCallback } from 'react';
import { useHistory } from 'react-router-dom';
import getPathWithUrlBase from 'Utilities/getPathWithUrlBase';

// What does something of its own when pressed inside a row.
const PRESSED_ON_ITS_OWN = 'a, button, input, label, select';

// Whether a press on a row is the row's: not one of its links, buttons or boxes, and not a window opened from it (React
// tells the row of those too).
function isRowsOwn({ currentTarget, target }: MouseEvent<HTMLElement>) {
  return (
    target instanceof Element &&
    currentTarget.contains(target) &&
    !target.closest(PRESSED_ON_ITS_OWN)
  );
}

// What pressing anywhere on a row does: opens its page or, while picking, ticks it.
function useRowPress(page: string, onPick?: (shiftKey: boolean) => void) {
  const history = useHistory();

  return useCallback(
    (event: MouseEvent<HTMLElement>) => {
      if (!isRowsOwn(event)) {
        return;
      }

      if (onPick) {
        onPick(event.shiftKey);
      } else if (!window.getSelection()?.toString()) {
        // Not the end of selecting the row's text, to copy a name.
        history.push(getPathWithUrlBase(page));
      }
    },
    [history, page, onPick]
  );
}

export default useRowPress;
