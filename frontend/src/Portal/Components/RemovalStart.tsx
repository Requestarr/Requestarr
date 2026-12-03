import React, { useCallback, useState } from 'react';
import Alert from 'Components/Alert';
import Button from 'Components/Link/Button';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import { kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import useDeletesFiles, { forceRemovalMessage } from '../useDeletesFiles';
import parseSeasons from './parseSeasons';
import RemovalScope, { RemovalChoice } from './RemovalScope';

interface RemovalStartProps {
  onStart: (seasons: number[], force: boolean) => void;

  // Opened from Force removal: Force starts ticked.
  isForce?: boolean;

  // Sonarr and Radarr don't have it (Not in library): the vote is the same, and if it passes the request leaves
  // Requestarr's lists with nothing deleted anywhere.
  isRecordOnly?: boolean;

  // No seasons to choose: the whole title goes (an artist, whose albums Discord's removal card chooses by name).
  isWholeOnly?: boolean;
}

// What a removal covers, then Start removal. Seasons that don't read as numbers start nothing, and Force asks once
// more before deleting, as Discord's "Confirm delete" does. With deleting turned off, it says nothing is deleted.
function RemovalStart({
  onStart,
  isForce = false,
  isRecordOnly = false,
  isWholeOnly = false,
}: RemovalStartProps) {
  const deletesFiles = useDeletesFiles();
  const [choice, setChoice] = useState<RemovalChoice>({
    seasons: '',
    force: isForce,
  });
  const [isConfirming, setIsConfirming] = useState(false);
  const seasons = parseSeasons(choice.seasons);

  const onStartPress = useCallback(() => {
    if (seasons && choice.force) {
      setIsConfirming(true);
    } else if (seasons) {
      onStart(seasons, false);
    }
  }, [seasons, choice, onStart]);
  const onForce = useCallback(() => {
    setIsConfirming(false);
    onStart(seasons ?? [], true);
  }, [seasons, onStart]);
  const onCancel = useCallback(() => setIsConfirming(false), []);

  return (
    <>
      {isRecordOnly && (
        <Alert kind={kinds.INFO}>{translate('PortalRecordOnlyNote')}</Alert>
      )}
      {!isRecordOnly && deletesFiles === false && (
        <Alert kind={kinds.INFO}>{translate('PortalDeletingOffNote')}</Alert>
      )}
      <RemovalScope
        choice={choice}
        withSeasons={!isRecordOnly && !isWholeOnly}
        onChange={setChoice}
      />
      <Button kind={kinds.DANGER} isDisabled={!seasons} onPress={onStartPress}>
        {translate('PortalActionRemove')}
      </Button>
      <ConfirmModal
        isOpen={isConfirming}
        kind={kinds.DANGER}
        title={translate('PortalRemovalForce')}
        message={
          isRecordOnly
            ? translate('PortalRecordOnlyForce')
            : forceRemovalMessage(deletesFiles)
        }
        confirmLabel={translate('PortalRemovalForce')}
        onConfirm={onForce}
        onCancel={onCancel}
      />
    </>
  );
}

export default RemovalStart;
