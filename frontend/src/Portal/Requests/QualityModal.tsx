import React, { useCallback, useState } from 'react';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import { inputTypes, kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import usePortal from '../usePortal';
import { actionHeading } from './ActionButton';

interface QualityProfile {
  id: number;
  name: string;
}

interface QualityModalProps {
  requestId: number;
  title: string;
  onQuality: (qualityProfileId: number) => void;
  onClose: () => void;
}

// Change quality on a music request, as Sonarr's Edit Series picks a quality profile: the artist's Lidarr's profiles,
// best first. Quality is the whole artist's, and a lower one deletes its files, as the help says.
function QualityModal(props: QualityModalProps) {
  const { requestId, title, onQuality, onClose } = props;
  const { data } = usePortal<QualityProfile[]>(
    `requests/${requestId}/qualities`
  );
  const [picked, setPicked] = useState<number>();
  const values = (data ?? []).map((q) => ({ key: q.id, value: q.name }));
  const value = picked ?? values[0]?.key;

  const onChange = useCallback(
    ({ value: next }: { value: number }) => setPicked(next),
    []
  );
  const onConfirm = useCallback(() => {
    if (value !== undefined) {
      onQuality(value);
    }
  }, [value, onQuality]);

  return (
    <ConfirmModal
      isOpen={true}
      title={actionHeading('changeQuality', title)}
      confirmLabel={translate('PortalActionChangeQuality')}
      kind={kinds.PRIMARY}
      cancelLabel={translate('Cancel')}
      message={
        <FormGroup>
          <FormLabel>{translate('PortalQuality')}</FormLabel>
          <FormInputGroup
            type={inputTypes.SELECT}
            name="quality"
            value={value ?? ''}
            values={values}
            helpText={translate('PortalQualityHelpText')}
            onChange={onChange}
          />
        </FormGroup>
      }
      onConfirm={onConfirm}
      onCancel={onClose}
    />
  );
}

export default QualityModal;
