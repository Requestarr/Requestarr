import React from 'react';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import { kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';

interface TurnOffDownloadsProps {
  isOpen: boolean;

  // How many people may download now.
  count: number;
  onConfirm: () => void;
  onCancel: () => void;
}

// Asks before downloads are turned off for everyone.
function TurnOffDownloads(props: TurnOffDownloadsProps) {
  const { isOpen, count, onConfirm, onCancel } = props;

  return (
    <ConfirmModal
      isOpen={isOpen}
      kind={kinds.DANGER}
      title={translate('PortalDownloadsTurnOff')}
      message={
        count === 1
          ? translate('PortalDownloadsTurnOffOne')
          : translate('PortalDownloadsTurnOffCount', { count })
      }
      confirmLabel={translate('PortalDownloadsTurnOffConfirm')}
      onConfirm={onConfirm}
      onCancel={onCancel}
    />
  );
}

export default TurnOffDownloads;
