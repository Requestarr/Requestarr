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

// The artist's Lidarr's profiles, best first, and the one it's on now.
interface QualityChoices {
  qualities: QualityProfile[];
  current: number | null;
}

interface QualityModalProps {
  requestId: number;
  title: string;
  onQuality: (qualityProfileId: number) => void;
  onClose: () => void;
}

// Change quality on a music request, as Sonarr's Edit Series picks a quality profile: the artist's Lidarr's profiles,
// best first, its own preselected. Quality is the whole artist's, and a lower one deletes its files, as the help says.
function QualityModal(props: QualityModalProps) {
  const { requestId, title, onQuality, onClose } = props;
  const { data } = usePortal<QualityChoices>(`requests/${requestId}/qualities`);
  const [picked, setPicked] = useState<number>();
  const values = (data?.qualities ?? []).map((q) => ({
    key: q.id,
    value: q.name,
  }));
  const current = data?.current ?? undefined;
  const value = picked ?? current;

  const onChange = useCallback(
    ({ value: next }: { value: number }) => setPicked(next),
    []
  );
  // Confirming the quality it's already on changes nothing, so it only closes.
  const onConfirm = useCallback(() => {
    if (value === undefined || value === current) {
      onClose();
    } else {
      onQuality(value);
    }
  }, [value, current, onQuality, onClose]);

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
