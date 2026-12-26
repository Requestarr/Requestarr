import React, { useCallback, useEffect, useState } from 'react';
import { useDispatch } from 'react-redux';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import { icons, kinds } from 'Helpers/Props';
import useHistoryPosting, {
  HistoryStatus,
} from 'Settings/Requestarr/useHistoryPosting';
import translate from 'Utilities/String/translate';
import { isImported } from '../portalText';
import { PortalMemberDetail } from '../PortalTypes';
import { actionLabel } from '../Requests/ActionButton';
import showOutcome from '../showOutcome';
import usePortalAction from '../usePortalAction';
import OnboardModal from './AddMembers/OnboardModal';
import { Who } from './AddMembers/useStartRun';
import EditAccessModal from './EditAccessModal';
import MediaAccountModal from './MediaAccount/MediaAccountModal';
import useMediaServer from './MediaAccount/useMediaServer';

type Dialog = 'remove' | 'account' | 'access' | 'cancelHistory' | 'onboard';

// Their account on the media server: named after the server, so its label isn't one of the actions' own.
const MEDIA_ACCOUNT = 'media-account';

// Posting an active member's imported requests in their channel; while anyone's history is being posted, also pausing,
// resuming or cancelling that.
function historyActions(detail: PortalMemberDetail, posting?: HistoryStatus) {
  const { status, importedRequests } = detail.member;

  if (status !== 'active' || !importedRequests) {
    return [];
  }

  switch (posting?.state) {
    case 'posting':
      return ['post-history', 'pause-history', 'cancel-history'];
    case 'paused':
      return ['post-history', 'resume-history', 'cancel-history'];
    default:
      return ['post-history'];
  }
}

// The actions a member's card in Discord has, by its name, for the member's status: onboarding someone known only from an
// import, or removed; otherwise suspend or unsuspend, change access, their media server account (with a server connected, or linked before), their imported history, and remove.
function actionsFor(
  detail: PortalMemberDetail,
  server?: string,
  posting?: HistoryStatus
) {
  const { status } = detail.member;

  if (status === 'removed' || isImported(status)) {
    return ['onboard'];
  }

  return [
    status === 'suspended' ? 'unsuspend' : 'suspend',
    'changeAccess',
    ...(server ? [MEDIA_ACCOUNT] : []),
    ...historyActions(detail, posting),
    'remove-member',
  ];
}

function labelOf(name: string, { member }: PortalMemberDetail, server = '') {
  if (name === MEDIA_ACCOUNT) {
    return member.mediaAccount
      ? server
      : translate('PortalLinkServer', { server });
  }

  return actionLabel(name);
}

const ICONS: Record<string, typeof icons.ADD> = {
  onboard: icons.ADD,
  suspend: icons.PAUSED,
  unsuspend: icons.RESTORE,
  changeAccess: icons.EDIT,
  [MEDIA_ACCOUNT]: icons.TV,
  'post-history': icons.ANNOUNCED,
  'pause-history': icons.PAUSED,
  'resume-history': icons.ARROW_RIGHT,
  'cancel-history': icons.CLOSE,
  'remove-member': icons.DELETE,
};

// What's done to the posting itself, whoever's history it is.
const POSTING_ACTIONS: Record<string, string> = {
  'pause-history': 'pause',
  'resume-history': 'resume',
};

const DIALOGS: Record<string, Dialog> = {
  changeAccess: 'access',
  [MEDIA_ACCOUNT]: 'account',
  'remove-member': 'remove',
  'cancel-history': 'cancelHistory',
  onboard: 'onboard',
};

// Imported history being posted, with why it couldn't be paused, resumed or cancelled in the sidebar's messages.
function useReportedPosting() {
  const dispatch = useDispatch();
  const posting = useHistoryPosting();
  const { problem } = posting;

  useEffect(() => {
    if (problem) {
      showOutcome(dispatch, 'portalAction', {
        isDone: false,
        message: problem,
      });
    }
  }, [dispatch, problem]);

  return posting;
}

interface MemberDialogsProps {
  detail: PortalMemberDetail;
  posting?: HistoryStatus;
  dialog?: Dialog;
  onAccessSaved: () => void;
  onRemove: () => void;
  onCancelHistory: () => void;
  onAccountSaved: () => void;
  onOnboarded: () => void;
  onClose: () => void;
}

// Who the Onboard window is for: this member, while it's open.
function onboarding({ member }: PortalMemberDetail, dialog?: Dialog): Who[] {
  return dialog === 'onboard' && member.discordId
    ? [
        {
          discordId: member.discordId,
          name: member.name,
          importedRequests: member.importedRequests,
        },
      ]
    : [];
}

// The windows a member's actions open: what's asked first, and the changes made in one.
function MemberDialogs({
  detail,
  posting,
  dialog,
  onAccessSaved,
  onRemove,
  onCancelHistory,
  onAccountSaved,
  onOnboarded,
  onClose,
}: MemberDialogsProps) {
  const { member } = detail;

  return (
    <>
      <ConfirmModal
        isOpen={dialog === 'remove'}
        kind={kinds.DANGER}
        title={translate('PortalActionRemoveMember')}
        message={translate('PortalRemoveMemberMessage', { name: member.name })}
        confirmLabel={translate('PortalActionRemoveMember')}
        onConfirm={onRemove}
        onCancel={onClose}
      />
      <ConfirmModal
        isOpen={dialog === 'cancelHistory'}
        kind={kinds.DANGER}
        title={translate('PortalActionCancelHistory')}
        message={translate('HistoryCancelMessage', {
          posted: posting?.posted ?? 0,
          total: posting?.total ?? 0,
        })}
        confirmLabel={translate('PortalActionCancelHistory')}
        onConfirm={onCancelHistory}
        onCancel={onClose}
      />
      <MediaAccountModal
        memberId={member.id}
        isOpen={dialog === 'account'}
        onDone={onAccountSaved}
        onModalClose={onClose}
      />
      <EditAccessModal
        member={member}
        isOpen={dialog === 'access'}
        onSaved={onAccessSaved}
        onModalClose={onClose}
      />
      <OnboardModal people={onboarding(detail, dialog)} onClose={onOnboarded} />
    </>
  );
}

// A member's page actions as toolbar buttons, as Sonarr main's SeriesDetails has its own: suspend and unsuspend at
// once; change access, their media server account, remove and onboard in their windows. Returns the buttons for the page's toolbar section
// to hold directly, and the windows.
function useMemberDetailActions(
  detail: PortalMemberDetail,
  onDone: () => void
) {
  const action = usePortalAction(onDone);
  const { status: postingStatus, act: actOnPosting } = useReportedPosting();
  const [dialog, setDialog] = useState<Dialog>();
  const { member } = detail;
  const connected = useMediaServer();
  const server = detail.mediaServer ?? connected;
  const path = `members/${member.id}`;
  const onClose = useCallback(() => setDialog(undefined), []);

  // Posting finished while asked: nothing is left to cancel.
  if (dialog === 'cancelHistory' && postingStatus?.state === 'idle') {
    setDialog(undefined);
  }
  const onOnboarded = useCallback(() => {
    setDialog(undefined);
    onDone();
  }, [onDone]);

  const onPress = useCallback(
    (name: string) => {
      if (DIALOGS[name]) {
        setDialog(DIALOGS[name]);
      } else if (POSTING_ACTIONS[name]) {
        actOnPosting(POSTING_ACTIONS[name]);
      } else {
        action.act(`${path}/${name}`);
      }
    },
    [action, path, actOnPosting]
  );
  const onCancelHistory = useCallback(() => {
    setDialog(undefined);
    actOnPosting('cancel');
  }, [actOnPosting]);
  const onRemove = useCallback(() => {
    setDialog(undefined);
    action.act(`${path}/remove`);
  }, [action, path]);

  const buttons = actionsFor(detail, server, postingStatus).map((name) => (
    <PageToolbarButton
      key={name}
      label={labelOf(name, detail, server)}
      iconName={ICONS[name]}
      isDisabled={action.isBusy}
      // eslint-disable-next-line react/jsx-no-bind -- a toolbar button per action, each pressing its own name
      onPress={() => onPress(name)}
    />
  ));

  const dialogs = (
    <MemberDialogs
      detail={detail}
      posting={postingStatus}
      dialog={dialog}
      onAccessSaved={onDone}
      onRemove={onRemove}
      onCancelHistory={onCancelHistory}
      onAccountSaved={onDone}
      onOnboarded={onOnboarded}
      onClose={onClose}
    />
  );

  return { buttons, dialogs };
}

export default useMemberDetailActions;
