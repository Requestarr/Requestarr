import React, { useCallback, useState } from 'react';
import Alert from 'Components/Alert';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import Column from 'Components/Table/Column';
import { kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import PortalList from '../Components/PortalList';
import useMediaServer from '../Members/MediaAccount/useMediaServer';
import { PortalMediaServerProblem } from '../PortalTypes';
import usePortalAction from '../usePortalAction';
import ProblemRow from './ProblemRow';
import ProblemsToolbar, { LIST } from './ProblemsToolbar';

// What's wrong on the media server (its daily check found it), each with what can be done about it. The list is read
// again as each is put right, through the server's live messages.
function ServerProblemsPage() {
  const server = useMediaServer();
  const [round, setRound] = useState(0);
  const onDone = useCallback(() => setRound((current) => current + 1), []);
  const action = usePortalAction(onDone);
  const problemRow = useCallback(
    (problem: PortalMediaServerProblem, columns: Column[]) => (
      <ProblemRow
        key={problem.id}
        problem={problem}
        columns={columns}
        server={server ?? ''}
        action={action}
      />
    ),
    [server, action]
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
      <ProblemsToolbar action={action} />

      <PageContentBody>
        <PortalList
          name={LIST}
          emptyText={translate('PortalServerProblemsEmpty', { server })}
          noMatchText={translate('PortalNothingFound')}
          round={round}
          renderRow={problemRow}
        />
      </PageContentBody>
    </PageContent>
  );
}

export default ServerProblemsPage;
