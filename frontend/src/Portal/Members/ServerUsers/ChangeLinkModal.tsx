import React, { useCallback, useState } from 'react';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import Button from 'Components/Link/Button';
import Modal from 'Components/Modal/Modal';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalFooter from 'Components/Modal/ModalFooter';
import ModalHeader from 'Components/Modal/ModalHeader';
import { inputTypes, kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import { MediaServerLink, PortalServerUsers } from '../../PortalTypes';

interface ChangeLinkModalContentProps {
  link: MediaServerLink;

  // Who it can go to: members without an account on the server.
  members: PortalServerUsers['members'];
  onSave: (memberId: number) => void;
  onModalClose: () => void;
}

function ChangeLinkModalContent(props: ChangeLinkModalContentProps) {
  const { link, members, onSave, onModalClose } = props;
  const current = String(link.memberId);
  const [picked, setPicked] = useState(current);
  const onChange = useCallback(
    ({ value }: { value: string }) => setPicked(value),
    []
  );
  const onSavePress = useCallback(
    () => onSave(Number(picked)),
    [onSave, picked]
  );

  return (
    <ModalContent onModalClose={onModalClose}>
      <ModalHeader>{link.account}</ModalHeader>

      <ModalBody>
        <FormGroup>
          <FormLabel>{translate('PortalDiscordMember')}</FormLabel>
          <FormInputGroup
            type={inputTypes.SELECT}
            name="member"
            value={picked}
            values={[
              { key: current, value: link.member },
              ...members.map((m) => ({ key: String(m.id), value: m.name })),
            ]}
            onChange={onChange}
          />
        </FormGroup>
      </ModalBody>

      <ModalFooter>
        <Button onPress={onModalClose}>{translate('Cancel')}</Button>
        <Button
          kind={kinds.PRIMARY}
          isDisabled={picked === current}
          onPress={onSavePress}
        >
          {translate('Save')}
        </Button>
      </ModalFooter>
    </ModalContent>
  );
}

interface ChangeLinkModalProps
  extends Omit<ChangeLinkModalContentProps, 'link'> {
  // The link being changed, while the window is open.
  link?: MediaServerLink;
}

// Whose account it is, picked anew, as Sonarr main's Series/Edit/EditSeriesModalContent edits a series.
function ChangeLinkModal({ link, ...props }: ChangeLinkModalProps) {
  return (
    <Modal isOpen={!!link} onModalClose={props.onModalClose}>
      {link && <ChangeLinkModalContent link={link} {...props} />}
    </Modal>
  );
}

export default ChangeLinkModal;
