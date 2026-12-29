import React, { useCallback, useEffect, useRef, useState } from 'react';
import { useDispatch } from 'react-redux';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import { icons } from 'Helpers/Props';
import { callApi } from 'Settings/Requestarr/requestarrApi';
import translate from 'Utilities/String/translate';
import showOutcome from '../showOutcome';
import usePortalAction from '../usePortalAction';

const ASK_EVERY_MS = 3000;

// server: whose name the button has; left out when there's nothing to put right.
interface MediaServerFixState {
  server?: string | null;
  isRunning: boolean;
  succeeded: boolean;
  message?: string | null;
}

// How the title's fix is going: asked when the page opens and after each press (round), then again every few seconds
// until it's over. Each new answer to a fix going on shows in the sidebar's messages; a read that fails is tried again.
function useFixState(path: string, round: number, onOver?: () => void) {
  const dispatch = useDispatch();
  const [state, setState] = useState<MediaServerFixState>();
  const said = useRef<string | null>();

  useEffect(() => {
    let isOver = false;
    let isAwaited = round > 0;
    let timer: ReturnType<typeof setTimeout> | undefined = undefined;

    // The same answer as last time is still this press's answer.
    said.current = undefined;

    const show = (answer: MediaServerFixState) => {
      if (isAwaited && answer.message && answer.message !== said.current) {
        showOutcome(dispatch, 'portalAction', {
          isDone: answer.isRunning || answer.succeeded,
          message: answer.message,
        });
      }

      if (isAwaited && !answer.isRunning) {
        onOver?.();
      }

      said.current = answer.message;
      isAwaited = answer.isRunning;
      setState(answer);
    };

    function ask() {
      const askAgainIfAwaited = () => {
        if (isAwaited && !isOver) {
          timer = setTimeout(ask, ASK_EVERY_MS);
        }
      };

      callApi<MediaServerFixState>(`/portal/${path}`)
        .then((answer) => !isOver && show(answer))
        .then(askAgainIfAwaited, askAgainIfAwaited);
    }

    ask();

    return () => {
      isOver = true;
      clearTimeout(timer);
    };
  }, [path, round, dispatch, onOver]);

  return state;
}

// "Fix in Plex": a title missing or wrong on the media server is put right there. page: the title's path in the API, a
// request's or a library title's; onOver: told as a fix ends, however it went. An element rather than a component: the
// toolbar section lays out its buttons by their own props.
function useMediaServerFix(page: string, onOver?: () => void) {
  const path = `${page}/media-server-fix`;
  const [round, setRound] = useState(0);
  const state = useFixState(path, round, onOver);
  // A refused press started nothing: the refusal stays on screen, not the last fix's answer.
  const onAsked = useCallback(
    (isStarted: boolean) => isStarted && setRound((current) => current + 1),
    []
  );
  const { act, isBusy } = usePortalAction(onAsked);
  const start = useCallback(() => act(path), [act, path]);

  return state?.server ? (
    <PageToolbarButton
      key="mediaServerFix"
      label={translate('PortalFixIn', { server: state.server })}
      iconName={icons.REFRESH}
      isSpinning={isBusy || state.isRunning}
      onPress={start}
    />
  ) : null;
}

export default useMediaServerFix;
