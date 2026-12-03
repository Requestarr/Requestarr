import React, { useCallback, useRef, useState } from 'react';
import { titleText } from '../portalText';
import { PortalRequest } from '../PortalTypes';
import usePortalAction from '../usePortalAction';
import RequestActionDialogs, { RequestDialog } from './RequestActionDialogs';

// Actions done at once, by the path after the request's own.
const AT_ONCE: Record<string, string> = {
  approve: 'approve',
  available: 'available',
  searchAgain: 'search-again',
  retry: 'retry',
  switchToDub: 'switch-to-dub',
  switchToSub: 'switch-to-sub',
};

// An open removal's actions done at once, by the path after the removal's own.
const REMOVAL_AT_ONCE: Record<string, string> = {
  dropRemoval: 'drop',
  deletedByHand: 'deleted-by-hand',
};

// A member's ask to switch the language, decided at once, as its card in Discord is: by the path after the ask's own.
const LANGUAGE_ASK_AT_ONCE: Record<string, string> = {
  approveSwitch: 'approve',
  denySwitch: 'deny',
};

// A member's ask to lower an artist's quality, decided at once as its card in Discord is.
const QUALITY_ASK_AT_ONCE: Record<string, string> = {
  approveQuality: 'approve',
  denyQuality: 'deny',
};

// Actions that ask something first, and the dialog that asks.
const ASKING: Record<string, RequestDialog> = {
  changeQuality: 'quality',
  deny: 'deny',
  cancel: 'cancel',
  addSeasons: 'seasons',
  remove: 'remove',
  forceRemoval: 'force',
};

// Where an action done at once goes: a removal's, an ask's, or the request's own.
function atOncePath(request: PortalRequest, name: string) {
  if (REMOVAL_AT_ONCE[name]) {
    return `removals/${request.removalId}/${REMOVAL_AT_ONCE[name]}`;
  }

  if (LANGUAGE_ASK_AT_ONCE[name]) {
    return `language-asks/${request.languageAskId}/${LANGUAGE_ASK_AT_ONCE[name]}`;
  }

  if (QUALITY_ASK_AT_ONCE[name]) {
    return `quality-asks/${request.qualityAskId}/${QUALITY_ASK_AT_ONCE[name]}`;
  }

  return `requests/${request.id}/${AT_ONCE[name]}`;
}

interface Asking {
  request: PortalRequest;
  dialog: RequestDialog;
}

type Answer = (to: string, body?: unknown, isForce?: boolean) => void;

// What each dialog's answer sends, for the request it asked about.
function useDialogAnswers(asking: Asking | undefined, answer: Answer) {
  const path = `requests/${asking?.request.id}`;
  const onReason = useCallback(
    (which: 'deny' | 'cancel', reason: string) =>
      answer(`${path}/${which}`, { reason }),
    [answer, path]
  );
  const onSeasons = useCallback(
    (seasons: number[], future: boolean) =>
      answer(`${path}/seasons`, { seasons, all: false, future }),
    [answer, path]
  );
  const onRemove = useCallback(
    (seasons: number[], force: boolean) =>
      answer(`${path}/removal`, { seasons, force }, force),
    [answer, path]
  );
  const onQuality = useCallback(
    (id: number) => answer(`${path}/quality`, { qualityProfileId: id }),
    [answer, path]
  );
  const onForce = useCallback(
    () => answer(`removals/${asking?.request.removalId}/force`, {}, true),
    [answer, asking]
  );

  return { onReason, onSeasons, onRemove, onQuality, onForce };
}

// Runs any of a request's actions by name, as its page and its row in a list offer them (the request's own list, from
// the same rules), asking first where Discord asks. One runner serves a whole list: its dialogs are
// for the request acted on last; onDone follows every action. onRequestGone: where to go when a forced removal of a
// request Sonarr and Radarr don't have just dropped it (its own page has nothing left to show).
function useRequestActionRunner(
  onDone: () => void,
  onRequestGone?: () => void
) {
  const isDropping = useRef(false);
  const afterAction = useCallback(
    (isDone: boolean) => {
      const isGone = isDropping.current && isDone;
      isDropping.current = false;

      if (isGone && onRequestGone) {
        onRequestGone();
      } else {
        onDone();
      }
    },
    [onDone, onRequestGone]
  );
  const action = usePortalAction(afterAction);
  const { act } = action;
  const [asking, setAsking] = useState<Asking>();

  const run = useCallback(
    (request: PortalRequest, name: string) => {
      if (ASKING[name]) {
        setAsking({ request, dialog: ASKING[name] });
      } else {
        act(atOncePath(request, name));
      }
    },
    [act]
  );

  const onClose = useCallback(() => setAsking(undefined), []);
  const answer = useCallback(
    (to: string, body?: unknown, isForce = false) => {
      isDropping.current = isForce && asking?.request.status === 'notInLibrary';
      setAsking(undefined);
      act(to, body);
    },
    [act, asking]
  );
  const answers = useDialogAnswers(asking, answer);

  const dialogs = (
    <RequestActionDialogs
      key={asking?.request.id ?? 'none'}
      dialog={asking?.dialog}
      requestId={asking?.request.id}
      title={asking ? titleText(asking.request) : ''}
      isRecordOnly={asking?.request.status === 'notInLibrary'}
      isWholeOnly={asking?.request.contentType === 'music'}
      {...answers}
      onClose={onClose}
    />
  );

  return { ...action, run, dialogs };
}

export default useRequestActionRunner;
