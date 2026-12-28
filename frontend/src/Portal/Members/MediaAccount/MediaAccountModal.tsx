import React, { useCallback, useState } from 'react';
import Alert from 'Components/Alert';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import Button from 'Components/Link/Button';
import SpinnerButton from 'Components/Link/SpinnerButton';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import Modal from 'Components/Modal/Modal';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalFooter from 'Components/Modal/ModalFooter';
import ModalHeader from 'Components/Modal/ModalHeader';
import { inputTypes, kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import { plainText } from '../../portalText';
import { MediaServerLink, MemberLinkChoices } from '../../PortalTypes';
import usePortal from '../../usePortal';
import usePortalAction from '../../usePortalAction';
import UnlinkModal from './UnlinkModal';
import styles from './MediaAccountModal.css';

// The picker's choices besides the server's accounts, which go by their share's ID there.
const UNPICKED = 'unpicked';
const INVITE = 'invite';

function ownerHint(ownsServer: boolean) {
  return ownsServer ? translate('PortalOwnsServer') : undefined;
}

function choicesOf({ link, accounts }: MemberLinkChoices) {
  return [
    {
      key: UNPICKED,
      value: link?.account ?? translate('PortalPickAccount'),
      hint: ownerHint(!!link?.owner),
    },
    ...accounts.map((a) => ({
      key: a.id,
      value: a.account,
      hint: ownerHint(a.ownsServer),
    })),
    { key: INVITE, value: translate('PortalInviteNew') },
  ];
}

interface AccountFieldsProps {
  choices: MemberLinkChoices;
  picked: string;
  invited: string;
  onPick: (change: { value: string }) => void;
  onInvitedChange: (change: { value: string }) => void;
}

function AccountFields(props: AccountFieldsProps) {
  const { choices, picked, invited, onPick, onInvitedChange } = props;
  const { server } = choices;

  return (
    <>
      {choices.error && <Alert kind={kinds.DANGER}>{choices.error}</Alert>}

      <FormGroup>
        <FormLabel>{translate('PortalServerAccount', { server })}</FormLabel>
        <FormInputGroup
          type={inputTypes.SELECT}
          name="account"
          value={picked}
          values={choicesOf(choices)}
          onChange={onPick}
        />
      </FormGroup>

      {picked === INVITE && (
        <FormGroup>
          <FormLabel>{translate('PortalUsernameOrEmail')}</FormLabel>
          <FormInputGroup
            type={inputTypes.TEXT}
            name="username"
            value={invited}
            helpText={translate('PortalInviteHelpText', { server })}
            onChange={onInvitedChange}
          />
        </FormGroup>
      )}
    </>
  );
}

// The account picked, or typed to invite someone new; empty while there's nothing to save.
function useAccountPick(choices?: MemberLinkChoices) {
  const [picked, setPicked] = useState(UNPICKED);
  const [invited, setInvited] = useState('');
  const onPick = useCallback(
    ({ value }: { value: string }) => setPicked(value),
    []
  );
  const onInvitedChange = useCallback(
    ({ value }: { value: string }) => setInvited(value),
    []
  );
  const account =
    picked === INVITE
      ? invited.trim()
      : choices?.accounts.find((a) => a.id === picked)?.account ?? '';

  return { account, fields: { picked, invited, onPick, onInvitedChange } };
}

interface MediaAccountModalContentProps {
  memberId: number;
  onDone: () => void;
  onModalClose: () => void;
}

function MediaAccountModalContent(props: MediaAccountModalContentProps) {
  const { memberId, onDone, onModalClose } = props;
  const path = `members/${memberId}/media-link`;
  const { data: choices, hasError } = usePortal<MemberLinkChoices>(path);
  const { account, fields } = useAccountPick(choices);
  const [unlinking, setUnlinking] = useState<MediaServerLink>();
  const onAnswer = useCallback(
    (isDone: boolean) => {
      if (isDone) {
        onModalClose();
        onDone();
      }
    },
    [onModalClose, onDone]
  );
  const { act, isBusy, outcome } = usePortalAction(onAnswer);
  const onSavePress = useCallback(
    () => act(path, { username: account }),
    [act, path, account]
  );
  const onUnlinkPress = useCallback(
    () => setUnlinking(choices?.link ?? undefined),
    [choices]
  );
  const onUnlinkCancel = useCallback(() => setUnlinking(undefined), []);
  const onUnlinkConfirm = useCallback(() => {
    setUnlinking(undefined);
    act(path, undefined, 'DELETE');
  }, [act, path]);

  return (
    <ModalContent onModalClose={onModalClose}>
      <ModalHeader>{choices?.server}</ModalHeader>

      <ModalBody>
        {!choices && !hasError && <LoadingIndicator />}

        {hasError && (
          <Alert kind={kinds.DANGER}>{translate('PortalLoadError')}</Alert>
        )}

        {outcome && !outcome.isDone && (
          <Alert kind={kinds.DANGER}>{plainText(outcome.message)}</Alert>
        )}

        {choices && <AccountFields choices={choices} {...fields} />}
      </ModalBody>

      <ModalFooter>
        {choices?.link && (
          <Button
            className={styles.unlinkButton}
            kind={kinds.DANGER}
            isDisabled={isBusy}
            onPress={onUnlinkPress}
          >
            {translate('PortalUnlink')}
          </Button>
        )}

        <Button onPress={onModalClose}>{translate('Cancel')}</Button>
        <SpinnerButton
          kind={kinds.PRIMARY}
          isSpinning={isBusy}
          isDisabled={!account || isBusy}
          onPress={onSavePress}
        >
          {translate('Save')}
        </SpinnerButton>
      </ModalFooter>

      <UnlinkModal
        server={choices?.server ?? ''}
        link={unlinking}
        onConfirm={onUnlinkConfirm}
        onCancel={onUnlinkCancel}
      />
    </ModalContent>
  );
}

interface MediaAccountModalProps extends MediaAccountModalContentProps {
  isOpen: boolean;
}

// A member's account on the media server: picked from those it's shared with, or someone new invited; and Unlink where
// Sonarr main's Series/Edit/EditSeriesModalContent has Delete.
function MediaAccountModal({ isOpen, ...props }: MediaAccountModalProps) {
  return (
    <Modal isOpen={isOpen} onModalClose={props.onModalClose}>
      {isOpen && <MediaAccountModalContent {...props} />}
    </Modal>
  );
}

export default MediaAccountModal;
