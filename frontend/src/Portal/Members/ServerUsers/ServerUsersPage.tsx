import React, { useCallback, useMemo } from 'react';
import { SelectProvider, useSelect } from 'App/SelectContext';
import Alert from 'Components/Alert';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import { kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import { PortalServerUsers } from '../../PortalTypes';
import usePortal from '../../usePortal';
import usePortalAction, { PortalAction } from '../../usePortalAction';
import LinkedUsers from './LinkedUsers';
import ServerUsersTable, { Row } from './ServerUsersTable';
import ServerUsersToolbar from './ServerUsersToolbar';
import UnlinkedMembers from './UnlinkedMembers';
import useDownloads, { Downloads } from './useDownloads';
import { LinkOutcome, useLink, usePicks } from './useServerUserLinks';

interface UsersProps {
  list: PortalServerUsers;
  rows: Row[];
  isRefreshing: boolean;
  reload: () => void;
  linking: ReturnType<typeof useLink>;
  linkAction: PortalAction;
  onLinkChanged: () => void;
}

// The accounts to match, or that there are none.
function ToMatch({
  list,
  rows,
  downloads,
  picks,
  onPick,
}: {
  list: PortalServerUsers;
  rows: Row[];
  downloads: Downloads;
} & ReturnType<typeof usePicks>) {
  const { error, server, downloadsNote } = list;

  if (rows.length) {
    return (
      <>
        <Alert kind={kinds.INFO}>
          <div>{translate('PortalMatchAccounts', { server })}</div>
          <div>{downloadsNote}</div>
        </Alert>
        <ServerUsersTable
          list={list}
          rows={rows}
          downloads={downloads}
          picks={picks}
          onPick={onPick}
        />
      </>
    );
  }

  return error ? null : (
    <Alert kind={kinds.INFO}>
      <div>{translate('PortalEveryoneLinked', { server })}</div>
      <div>{downloadsNote}</div>
    </Alert>
  );
}

// What the server couldn't be asked, or didn't say.
function Unread({ list }: { list: PortalServerUsers }) {
  const { error, ownerKnown, server } = list;

  return (
    <>
      {error && <Alert kind={kinds.DANGER}>{error}</Alert>}
      {!ownerKnown && (
        <Alert kind={kinds.WARNING}>
          {translate('PortalOwnerUnknown', { server })}
        </Alert>
      )}
    </>
  );
}

function Outcome({ outcome }: { outcome?: LinkOutcome }) {
  return outcome ? (
    <Alert kind={outcome.isDone ? kinds.SUCCESS : kinds.DANGER}>
      {outcome.message}
    </Alert>
  ) : null;
}

function Users(props: UsersProps) {
  const {
    list,
    rows,
    isRefreshing,
    reload,
    linking,
    linkAction,
    onLinkChanged,
  } = props;
  const [{ selectedState }] = useSelect();
  const { picks, onPick } = usePicks(rows);
  const downloads = useDownloads(list, reload);
  const { isLinking, outcome, link } = linking;
  const confirmed = useMemo(
    () => rows.filter((r) => selectedState[r.id] && picks[r.id] != null),
    [rows, selectedState, picks]
  );
  const onLinkPress = useCallback(() => {
    const names = new Map(list.members.map((m) => [m.id, m.name]));
    link(
      confirmed.map((r) => ({
        memberId: picks[r.id] as number,
        username: r.username || r.email,
      })),
      names
    );
  }, [confirmed, picks, list.members, link]);

  return (
    <PageContent
      title={translate('PortalServerUsers', { server: list.server })}
    >
      <ServerUsersToolbar
        list={list}
        downloads={downloads}
        confirmed={confirmed.length}
        isRefreshing={isRefreshing}
        isLinking={isLinking}
        onRefreshPress={reload}
        onLinkPress={onLinkPress}
      />
      <PageContentBody>
        <Outcome outcome={outcome} />
        <Outcome outcome={downloads.notice} />
        <Unread list={list} />
        <ToMatch
          list={list}
          rows={rows}
          downloads={downloads}
          picks={picks}
          onPick={onPick}
        />
        <UnlinkedMembers list={list} picks={picks} onLinked={onLinkChanged} />
        <LinkedUsers list={list} action={linkAction} downloads={downloads} />
      </PageContentBody>
    </PageContent>
  );
}

// Members, then the media server's users: its owner and everyone it's shared with who isn't a member's account yet, each
// with the member whose name matches, linked together without inviting anyone again; below them the members without an
// account, and everyone linked, to change or undo.
function ServerUsersPage() {
  const { data, isLoading, hasError, reload } =
    usePortal<PortalServerUsers>('server-users');
  // Above the list, which starts afresh once someone is linked: the outcome stays to be read.
  const linking = useLink(reload);
  const { clearOutcome } = linking;
  const onLinkChanged = useCallback(() => {
    clearOutcome();
    reload();
  }, [clearOutcome, reload]);
  const linkAction = usePortalAction(onLinkChanged);
  const rows = useMemo(
    () =>
      (data?.users ?? []).map((user, index) => ({
        ...user,
        shareId: user.id,
        id: index + 1,
      })),
    [data]
  );
  // Who's listed, and who can be picked: once either changes (someone linked, changed or unlinked), the picks start
  // again from the suggestions.
  const listed = [
    ...rows.map((r) => `${r.shareId}:${r.match}:${r.memberId}`),
    ...(data?.members ?? []).map((m) => m.id),
  ].join();

  if (hasError) {
    return (
      <PageContent title={translate('PortalMembers')}>
        <PageContentBody>
          <Alert kind={kinds.INFO}>{translate('PortalNoMediaServer')}</Alert>
        </PageContentBody>
      </PageContent>
    );
  }

  if (!data) {
    return <LoadingIndicator />;
  }

  return (
    <SelectProvider key={listed} items={rows}>
      <Users
        list={data}
        rows={rows}
        isRefreshing={isLoading}
        reload={reload}
        linking={linking}
        linkAction={linkAction}
        onLinkChanged={onLinkChanged}
      />
    </SelectProvider>
  );
}

export default ServerUsersPage;
