import React, { useCallback, useEffect, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import AppState from 'App/State/AppState';
import Alert from 'Components/Alert';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import Modal from 'Components/Modal/Modal';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalHeader from 'Components/Modal/ModalHeader';
import usePrevious from 'Helpers/Hooks/usePrevious';
import { kinds, sizes } from 'Helpers/Props';
import PendingChangesModal from 'Settings/PendingChangesModal';
import { clearPendingChanges } from 'Store/Actions/baseActions';
import {
  cancelSaveMediaServer,
  cancelTestMediaServer,
  deleteMediaServer,
  saveMediaServer,
  testMediaServer,
} from 'Store/Actions/settingsActions';
import translate from 'Utilities/String/translate';
import ConnectionFailure from '../ConnectionFailure';
import ConnectionModalFooter from '../ConnectionModalFooter';
import useLeaveWarning from '../useLeaveWarning';
import MediaServerForm from './MediaServerForm';
import {
  MEDIA_SERVERS_SECTION,
  useMediaServerSettings,
} from './mediaServerSettings';

interface DeleteMediaServerModalProps {
  id: number;
  name: string;
  isOpen: boolean;
  onDeleted: () => void;
  onCancel: () => void;
}

// Servarr's delete confirm, as Prowlarr's application modal asks before Delete; closed once the delete goes through.
function DeleteMediaServerModal(props: DeleteMediaServerModalProps) {
  const { id, name, isOpen, onDeleted, onCancel } = props;
  const dispatch = useDispatch();
  const { isDeleting, deleteError } = useSelector(
    (state: AppState) => state.settings.mediaServers
  );
  const wasDeleting = usePrevious(isDeleting);

  useEffect(() => {
    if (wasDeleting && !isDeleting && !deleteError) {
      onDeleted();
    }
  }, [wasDeleting, isDeleting, deleteError, onDeleted]);

  const onConfirm = useCallback(
    () => dispatch(deleteMediaServer({ id })),
    [dispatch, id]
  );

  return (
    <ConfirmModal
      isOpen={isOpen}
      kind={kinds.DANGER}
      title={translate('InstanceDeleteTitle', { name })}
      message={translate('MediaServerDeleteMessage', { name })}
      confirmLabel={translate('Delete')}
      isSpinning={isDeleting}
      onConfirm={onConfirm}
      onCancel={onCancel}
    />
  );
}

interface EditMediaServerModalContentProps {
  id?: number;
  onModalClose: () => void;
  onCancel: () => void;
}

// Prowlarr's EditApplicationModalContent with its connector, as hooks: the form, then Delete, Show Advanced, Test,
// Cancel and Save; closed once a save goes through.
function EditMediaServerModalContent(props: EditMediaServerModalContentProps) {
  const { id, onModalClose, onCancel } = props;
  const dispatch = useDispatch();
  const settings = useMediaServerSettings(id);
  const { isFetching, error, isSaving, saveError, isTesting, item } = settings;
  const wasSaving = usePrevious(isSaving);
  const [isDeleting, setIsDeleting] = useState(false);

  useEffect(() => {
    if (wasSaving && !isSaving && !saveError) {
      onModalClose();
    }
  }, [wasSaving, isSaving, saveError, onModalClose]);

  const onSavePress = useCallback(
    () => dispatch(saveMediaServer({ id })),
    [dispatch, id]
  );
  const onTestPress = useCallback(
    () => dispatch(testMediaServer({ id })),
    [dispatch, id]
  );
  const onDeletePress = useCallback(() => setIsDeleting(true), []);
  const onDeleteCancel = useCallback(() => setIsDeleting(false), []);

  const title = id
    ? translate('InstanceEditTitle', { name: item.name.value })
    : translate('InstanceAddTitle', { type: item.implementationName });

  return (
    <ModalContent onModalClose={onCancel}>
      <ModalHeader>{title}</ModalHeader>

      <ModalBody>
        {isFetching && <LoadingIndicator />}

        {!isFetching && !!error && (
          <Alert kind={kinds.DANGER}>
            {translate('MediaServersLoadError')}
          </Alert>
        )}

        {!isFetching && !error && <MediaServerForm settings={settings} />}

        <ConnectionFailure error={saveError} />
      </ModalBody>

      <ConnectionModalFooter
        isReadOnly={false}
        isSaving={isSaving}
        isTesting={isTesting}
        testError={saveError}
        canSave={true}
        hasAdvanced={true}
        onDelete={id ? onDeletePress : undefined}
        onTest={onTestPress}
        onCancel={onCancel}
        onSave={onSavePress}
      />

      {id && (
        <DeleteMediaServerModal
          id={id}
          name={item.name.value}
          isOpen={isDeleting}
          onDeleted={onModalClose}
          onCancel={onDeleteCancel}
        />
      )}
    </ModalContent>
  );
}

interface EditMediaServerModalProps {
  isOpen: boolean;
  id?: number;
  onModalClose: () => void;
}

// Adds a media server, or changes the saved one, as Prowlarr's EditApplicationModal(Connector): closing it drops the
// changes not saved and stops a save or test still running. Leaving with changes not saved asks first.
function EditMediaServerModal({
  isOpen,
  id,
  onModalClose,
}: EditMediaServerModalProps) {
  const dispatch = useDispatch();
  const { hasPendingChanges, item } = useMediaServerSettings(id);

  const onClose = useCallback(() => {
    dispatch(clearPendingChanges({ section: MEDIA_SERVERS_SECTION }));
    dispatch(cancelTestMediaServer({ section: MEDIA_SERVERS_SECTION }));
    dispatch(cancelSaveMediaServer({ section: MEDIA_SERVERS_SECTION }));
    onModalClose();
  }, [dispatch, onModalClose]);
  const leave = useLeaveWarning(isOpen && hasPendingChanges, onClose);

  return (
    <Modal isOpen={isOpen} size={sizes.LARGE} onModalClose={leave.onClose}>
      {isOpen && (
        <EditMediaServerModalContent
          id={id}
          onModalClose={onClose}
          onCancel={leave.onClose}
        />
      )}

      <PendingChangesModal
        isOpen={leave.isAsking}
        message={translate('InstanceUnsavedChanges', {
          // Nothing picked yet (the modal is closed): no type to name.
          app: item.implementation?.value ?? '',
        })}
        onConfirm={leave.onConfirm}
        onCancel={leave.onCancel}
      />
    </Modal>
  );
}

export default EditMediaServerModal;
