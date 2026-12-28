import React from 'react';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import { kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import { MediaServerLink } from '../../PortalTypes';

interface UnlinkModalProps {
  server: string;

  // The link asked about, while the window is open.
  link?: MediaServerLink;
  onConfirm: () => void;
  onCancel: () => void;
}

function questionFor(link: MediaServerLink) {
  if (link.owner) {
    return 'PortalUnlinkOwner';
  }

  return link.losesLibraries ? 'PortalUnlinkLoses' : 'PortalUnlinkKeeps';
}

// Asks before an account is unlinked, saying what happens to the libraries it's shared.
function UnlinkModal({ server, link, onConfirm, onCancel }: UnlinkModalProps) {
  return (
    <ConfirmModal
      isOpen={!!link}
      kind={kinds.DANGER}
      title={translate('PortalUnlink')}
      message={
        link &&
        translate(questionFor(link), {
          account: link.account,
          member: link.member,
          server,
        })
      }
      confirmLabel={translate('PortalUnlink')}
      onConfirm={onConfirm}
      onCancel={onCancel}
    />
  );
}

export default UnlinkModal;
