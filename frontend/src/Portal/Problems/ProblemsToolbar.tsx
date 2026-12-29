import React, { useCallback, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import * as commandNames from 'Commands/commandNames';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import PageToolbar from 'Components/Page/Toolbar/PageToolbar';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import PageToolbarSection from 'Components/Page/Toolbar/PageToolbarSection';
import TableOptionsModalWrapper from 'Components/Table/TableOptions/TableOptionsModalWrapper';
import { align, icons, kinds } from 'Helpers/Props';
import { callApi } from 'Settings/Requestarr/requestarrApi';
import { executeCommand } from 'Store/Actions/commandActions';
import createCommandExecutingSelector from 'Store/Selectors/createCommandExecutingSelector';
import translate from 'Utilities/String/translate';
import { usePortalListOptions } from '../Components/PortalList';
import PortalListFilterMenu from '../Components/PortalListFilterMenu';
import { PortalMediaServerProblem } from '../PortalTypes';
import showOutcome from '../showOutcome';
import { PortalAction } from '../usePortalAction';

export const LIST = 'mediaServerProblems';
export const PROBLEMS = 'media-server/problems';

const LISTS = [LIST];

// Fix all asks first, with what it would do (the server counts that over every page). With nothing it could do, the
// server says so.
function useFixAll(action: PortalAction) {
  const [question, setQuestion] = useState<string>();
  const onClose = useCallback(() => setQuestion(undefined), []);
  const dispatch = useDispatch();
  const onConfirm = useCallback(() => {
    onClose();
    action.act(`${PROBLEMS}/fix`);
  }, [action, onClose]);
  const onPress = useCallback(() => {
    callApi<{ question: string | null }>(`/portal/${PROBLEMS}/fix`).then(
      (answer) =>
        answer.question ? setQuestion(answer.question) : onConfirm(),
      () =>
        showOutcome(dispatch, 'portalAction', {
          isDone: false,
          message: translate('PortalLoadError'),
        })
    );
  }, [dispatch, onConfirm]);

  return { question, onPress, onConfirm, onClose };
}

// Check now and Fix all, as Sonarr's Wanted, then Missing has Search All, which asks first too; Options and the Filter
// menu on the right, as its History.
function ProblemsToolbar({ action }: { action: PortalAction }) {
  const { list, onTableOptionChange } = usePortalListOptions(LIST);
  const fixAll = useFixAll(action);
  const dispatch = useDispatch();
  const isChecking = useSelector(
    createCommandExecutingSelector(commandNames.MEDIA_SERVER_LIBRARY_CHECK)
  );
  const onCheckPress = useCallback(() => {
    dispatch(executeCommand({ name: commandNames.MEDIA_SERVER_LIBRARY_CHECK }));
  }, [dispatch]);
  const isAnyLeft = (list.items as PortalMediaServerProblem[]).some(
    (problem) => !problem.isFixing
  );

  return (
    <>
      <PageToolbar>
        <PageToolbarSection>
          <PageToolbarButton
            label={translate('PortalActionCheck')}
            iconName={icons.REFRESH}
            spinningName={icons.REFRESH}
            isSpinning={isChecking}
            onPress={onCheckPress}
          />

          <PageToolbarButton
            label={translate('PortalFixAll')}
            iconName={icons.EDIT}
            isDisabled={!isAnyLeft || action.isBusy}
            onPress={fixAll.onPress}
          />
        </PageToolbarSection>

        <PageToolbarSection alignContent={align.RIGHT} collapseButtons={false}>
          <TableOptionsModalWrapper
            columns={list.columns}
            pageSize={list.pageSize}
            onTableOptionChange={onTableOptionChange}
          >
            <PageToolbarButton
              label={translate('Options')}
              iconName={icons.TABLE}
            />
          </TableOptionsModalWrapper>

          <PortalListFilterMenu lists={LISTS} />
        </PageToolbarSection>
      </PageToolbar>

      <ConfirmModal
        isOpen={!!fixAll.question}
        kind={kinds.DEFAULT}
        title={translate('PortalFixAll')}
        message={fixAll.question ?? ''}
        confirmLabel={translate('PortalFixAll')}
        onConfirm={fixAll.onConfirm}
        onCancel={fixAll.onClose}
      />
    </>
  );
}

export default ProblemsToolbar;
