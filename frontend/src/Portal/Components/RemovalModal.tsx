import React from 'react';
import Modal from 'Components/Modal/Modal';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalHeader from 'Components/Modal/ModalHeader';
import { actionHeading } from '../Requests/ActionButton';
import RemovalStart from './RemovalStart';

interface RemovalModalProps {
  isOpen: boolean;
  title?: string;

  // Sonarr and Radarr don't have the title: see RemovalStart.
  isRecordOnly: boolean;

  // Music: the whole artist only here; Discord's removal card chooses albums by name.
  isWholeOnly?: boolean;

  // Opened from Force removal.
  isForce?: boolean;
  onStart: (seasons: number[], force: boolean) => void;
  onClose: () => void;
}

// Start removal on a request's title: what it covers, then Start removal (Force asks once more). Each opening starts
// empty.
function RemovalModal(props: RemovalModalProps) {
  const {
    isOpen,
    title,
    isRecordOnly,
    isWholeOnly,
    isForce = false,
    onStart,
    onClose,
  } = props;

  return (
    <Modal isOpen={isOpen} onModalClose={onClose}>
      <ModalContent onModalClose={onClose}>
        <ModalHeader>
          {actionHeading(isForce ? 'forceRemoval' : 'remove', title)}
        </ModalHeader>
        <ModalBody>
          {isOpen && (
            <RemovalStart
              isRecordOnly={isRecordOnly}
              isWholeOnly={isWholeOnly}
              isForce={isForce}
              onStart={onStart}
            />
          )}
        </ModalBody>
      </ModalContent>
    </Modal>
  );
}

export default RemovalModal;
