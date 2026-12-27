import React, { useCallback, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import * as commandNames from 'Commands/commandNames';
import Alert from 'Components/Alert';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import PageToolbar from 'Components/Page/Toolbar/PageToolbar';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import PageToolbarSection from 'Components/Page/Toolbar/PageToolbarSection';
import RelativeDateCell from 'Components/Table/Cells/RelativeDateCell';
import TableRowCell from 'Components/Table/Cells/TableRowCell';
import Column from 'Components/Table/Column';
import TableOptionsModalWrapper from 'Components/Table/TableOptions/TableOptionsModalWrapper';
import TableRow from 'Components/Table/TableRow';
import { align, icons, kinds } from 'Helpers/Props';
import { executeCommand } from 'Store/Actions/commandActions';
import createCommandExecutingSelector from 'Store/Selectors/createCommandExecutingSelector';
import translate from 'Utilities/String/translate';
import PortalList, {
  usePortalListOptions,
  visibleCells,
} from '../Components/PortalList';
import useMediaServer from '../Members/MediaAccount/useMediaServer';
import { PortalMediaServerProblem } from '../PortalTypes';
import ActionButton from '../Requests/ActionButton';
import usePortalAction, { PortalAction } from '../usePortalAction';
import styles from '../Portal.css';

const LIST = 'mediaServerProblems';
const PROBLEMS = 'media-server/problems';

interface ToolbarProps {
  server: string;
  action: PortalAction;
}

// Check now and Fix all, as Sonarr's Wanted, then Missing has Search All, which asks first too.
function ProblemsToolbar({ server, action }: ToolbarProps) {
  const { list, onTableOptionChange } = usePortalListOptions(LIST);
  const [isConfirming, setIsConfirming] = useState(false);
  const dispatch = useDispatch();
  const isChecking = useSelector(
    createCommandExecutingSelector(commandNames.MEDIA_SERVER_LIBRARY_CHECK)
  );
  const onCheckPress = useCallback(() => {
    dispatch(executeCommand({ name: commandNames.MEDIA_SERVER_LIBRARY_CHECK }));
  }, [dispatch]);
  const onFixAllPress = useCallback(() => setIsConfirming(true), []);
  const onClose = useCallback(() => setIsConfirming(false), []);
  const onConfirm = useCallback(() => {
    setIsConfirming(false);
    action.act(`${PROBLEMS}/fix`);
  }, [action]);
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
            onPress={onFixAllPress}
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
        </PageToolbarSection>
      </PageToolbar>

      <ConfirmModal
        isOpen={isConfirming}
        kind={kinds.DEFAULT}
        title={translate('PortalFixAll')}
        message={translate('PortalFixAllConfirm', { server })}
        confirmLabel={translate('PortalFixAll')}
        onConfirm={onConfirm}
        onCancel={onClose}
      />
    </>
  );
}

function FixCell({
  problem,
  action,
}: {
  problem: PortalMediaServerProblem;
  action: PortalAction;
}) {
  const onPress = useCallback(
    () => action.act(`${PROBLEMS}/${problem.id}/fix`),
    [action, problem.id]
  );

  return (
    <TableRowCell className={styles.actions}>
      <ActionButton action="fix" isBusy={problem.isFixing} onPress={onPress} />
    </TableRowCell>
  );
}

// What's wrong on the media server (its daily check found it), each with Fix. The list is read again as each is put
// right, through the server's live messages.
function ServerProblemsPage() {
  const server = useMediaServer();
  const [round, setRound] = useState(0);
  const onDone = useCallback(() => setRound((current) => current + 1), []);
  const action = usePortalAction(onDone);
  const problemRow = useCallback(
    (problem: PortalMediaServerProblem, columns: Column[]) => (
      <TableRow>
        {visibleCells(columns, {
          title: <TableRowCell>{problem.title}</TableRowCell>,
          problem: (
            <TableRowCell>
              {problem.problem}
              {!!problem.reason && (
                <div className={styles.muted}>{problem.reason}</div>
              )}
            </TableRowCell>
          ),
          found: <RelativeDateCell date={problem.found} />,
          actions: <FixCell problem={problem} action={action} />,
        })}
      </TableRow>
    ),
    [action]
  );

  if (!server) {
    return (
      <PageContent title={translate('Activity')}>
        <PageContentBody>
          <Alert kind={kinds.INFO}>{translate('PortalNoMediaServer')}</Alert>
        </PageContentBody>
      </PageContent>
    );
  }

  return (
    <PageContent title={translate('PortalServerProblems', { server })}>
      <ProblemsToolbar server={server} action={action} />

      <PageContentBody>
        <PortalList
          name={LIST}
          emptyText={translate('PortalServerProblemsEmpty', { server })}
          round={round}
          renderRow={problemRow}
        />
      </PageContentBody>
    </PageContent>
  );
}

export default ServerProblemsPage;
