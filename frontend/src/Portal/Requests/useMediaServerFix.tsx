import React, { useCallback, useEffect, useRef } from 'react';
import { useDispatch } from 'react-redux';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import { icons } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import showOutcome from '../showOutcome';
import usePortal from '../usePortal';
import usePortalAction from '../usePortalAction';

const ASK_EVERY_MS = 3000;

// server: whose name the button has; left out when there's nothing to put right.
interface MediaServerFixState {
  server?: string | null;
  isRunning: boolean;
  succeeded: boolean;
  message?: string | null;
}

// "Fix in Plex": a title missing or wrong on the media server is put right there. The server takes its time, so the page
// asks how it's going until it's done, and each new answer shows in the sidebar's messages. An element rather than a
// component: the toolbar section lays out its buttons by their own props.
function useMediaServerFix(requestId: number) {
  const path = `requests/${requestId}/media-server-fix`;
  const dispatch = useDispatch();
  const { data, reload } = usePortal<MediaServerFixState>(path);
  const isAwaited = useRef(false);
  const said = useRef<string | null>();

  useEffect(() => {
    if (!data) {
      return undefined;
    }

    if (isAwaited.current && data.message && data.message !== said.current) {
      showOutcome(dispatch, 'portalAction', {
        isDone: data.isRunning || data.succeeded,
        message: data.message,
      });
    }

    said.current = data.message;
    isAwaited.current = data.isRunning;

    if (!data.isRunning) {
      return undefined;
    }

    const timer = setTimeout(reload, ASK_EVERY_MS);

    return () => clearTimeout(timer);
  }, [data, dispatch, reload]);

  const onAsked = useCallback(
    (isDone: boolean) => {
      isAwaited.current = isDone;
      reload();
    },
    [reload]
  );
  const { act, isBusy } = usePortalAction(onAsked);
  const start = useCallback(() => act(path), [act, path]);

  return data?.server ? (
    <PageToolbarButton
      key="mediaServerFix"
      label={translate('PortalFixIn', { server: data.server })}
      iconName={icons.REFRESH}
      isSpinning={isBusy || data.isRunning}
      onPress={start}
    />
  ) : null;
}

export default useMediaServerFix;
