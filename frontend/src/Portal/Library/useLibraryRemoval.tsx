import React, { useCallback, useState } from 'react';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import ForceRemovalConfirm from '../Components/ForceRemovalConfirm';
import RemovalModal from '../Components/RemovalModal';
import { toolbarActions } from '../Components/Select/selectActions';
import { PortalLibraryPage, PortalRemoval } from '../PortalTypes';
import { REMOVAL_AT_ONCE } from '../Requests/useRequestActionRunner';
import usePortalAction from '../usePortalAction';

// An open removal is forced or dropped, as on a request's page; otherwise one can be started or forced.
function actionsFor(openRemoval?: PortalRemoval) {
  if (!openRemoval) {
    return ['remove', 'forceRemoval'];
  }

  return openRemoval.status === 'deleteByHand'
    ? ['deletedByHand', 'dropRemoval']
    : ['forceRemoval', 'dropRemoval'];
}

// A library title's removal, as a request's page has it: its toolbar buttons and the question they ask first.
function useLibraryRemoval(
  title: PortalLibraryPage,
  path: string,
  onDone: () => void
) {
  const { openRemoval } = title;
  const [asking, setAsking] = useState<string>();
  const { act, isBusy } = usePortalAction(onDone);
  const onClose = useCallback(() => setAsking(undefined), []);
  const onAction = (name: string) =>
    REMOVAL_AT_ONCE[name]
      ? act(`removals/${openRemoval?.id}/${REMOVAL_AT_ONCE[name]}`)
      : setAsking(name);
  const onForceOpen = useCallback(() => {
    setAsking(undefined);
    act(`removals/${openRemoval?.id}/force`);
  }, [act, openRemoval]);
  const onStart = useCallback(
    (seasons: number[], force: boolean) => {
      setAsking(undefined);
      act(`${path}/removal`, { seasons, force });
    },
    [act, path]
  );

  return {
    buttons: toolbarActions(
      [],
      [title],
      () => actionsFor(openRemoval),
      onAction
    ).map((action) => (
      <PageToolbarButton
        key={action.name}
        label={action.label}
        iconName={action.iconName}
        isDisabled={isBusy}
        onPress={action.onPress}
      />
    )),
    dialog: (
      <>
        {openRemoval && asking && (
          <ForceRemovalConfirm onConfirm={onForceOpen} onCancel={onClose} />
        )}
        <RemovalModal
          isOpen={!openRemoval && !!asking}
          title={title.label}
          isForce={asking === 'forceRemoval'}
          isRecordOnly={false}
          isWholeOnly={title.contentType === 'music'}
          onStart={onStart}
          onClose={onClose}
        />
      </>
    ),
  };
}

export default useLibraryRemoval;
