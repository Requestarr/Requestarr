import React, { useCallback, useState } from 'react';
import Link from 'Components/Link/Link';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import RelativeDateCell from 'Components/Table/Cells/RelativeDateCell';
import TableRowCell from 'Components/Table/Cells/TableRowCell';
import Column from 'Components/Table/Column';
import TableRow from 'Components/Table/TableRow';
import translate from 'Utilities/String/translate';
import PageRow from '../Components/PageRow';
import Person from '../Components/Person';
import PortalList, { visibleCells } from '../Components/PortalList';
import PortalListToolbar from '../Components/PortalListToolbar';
import RemovalActions from '../Components/RemovalActions';
import { libraryPath } from '../Library/libraryText';
import { queueKindText } from '../portalText';
import { PortalQueueItem } from '../PortalTypes';
import ActionButton from '../Requests/ActionButton';
import usePortalAction, { PortalAction } from '../usePortalAction';
import TitleRemovals from './TitleRemovals';
import styles from '../Portal.css';

// Pages for the items that have no request: the person asking to join, the instance that's down, and the connections
// where an instance is given the purpose nobody has.
const PAGES: Record<string, string> = {
  accessRequest: '/activity/access-requests',
  instanceDown: '/system/outages',
  noAllOther: '/settings/connections',
};

// The page that acts on the item: its request, its title, or the access requests, outages or connections. Some have
// none.
function pageOf(item: PortalQueueItem): string | undefined {
  if (item.requestId) {
    return `/requests/${item.requestId}`;
  }

  return item.library ? libraryPath(item.library) : PAGES[item.kind];
}

// The item's title opens the page that acts on it, as the rest of its row does; a member's name opens the member.
function TitleCell({ item }: { item: PortalQueueItem }) {
  const title = item.title ?? '';
  const page = pageOf(item);

  return (
    <TableRowCell>{page ? <Link to={page}>{title}</Link> : title}</TableRowCell>
  );
}

function WhoCell({ item }: { item: PortalQueueItem }) {
  const who = item.who ?? '';

  return (
    <TableRowCell>
      {item.memberId ? (
        <Link to={`/members/${item.memberId}`}>
          <Person
            name={who}
            handle={item.whoHandle}
            avatar={item.whoAvatar}
            size="small"
          />
        </Link>
      ) : (
        who
      )}
    </TableRowCell>
  );
}

interface ItemActionsProps {
  item: PortalQueueItem;
  action: PortalAction;
}

// Items decided right here, by the path their Approve and Deny go to.
const DECIDED_AT: Record<string, string> = {
  mediaServerLink: 'media-links',
  languageSwitch: 'language-asks',
  qualitySwitch: 'quality-asks',
  upgradeAsk: 'upgrade-asks',
};

// The actions an item has right here, as its card in the admin channel does: a media server link request and an ask to
// switch a show's language are decided, and a removal of a title nobody requested (it has no request page) is forced
// or dropped.
function ItemActions({ item, action }: ItemActionsProps) {
  const id = item.key.slice(1);
  const decidedAt = DECIDED_AT[item.kind];
  const onPress = useCallback(
    (name: string) => action.act(`${decidedAt}/${id}/${name}`),
    [action, decidedAt, id]
  );

  return (
    <TableRowCell className={styles.actions}>
      {decidedAt &&
        ['approve', 'deny'].map((name) => (
          <ActionButton
            key={name}
            action={name}
            isBusy={action.isBusy}
            onPress={onPress}
          />
        ))}
      {(item.kind === 'removal' || item.kind === 'deleteByHand') &&
        !item.requestId && (
          <RemovalActions
            removalId={id}
            action={action}
            byHand={item.kind === 'deleteByHand'}
            isRecordOnly={item.recordOnly}
          />
        )}
    </TableRowCell>
  );
}

// What's waiting on an admin, a page at a time: the same items, in the same order, as the admin channel's queue, each
// opening the page that acts on it; after an action the page shown is read again.
function QueuePage() {
  const [round, setRound] = useState(0);
  const onDone = useCallback(() => setRound((current) => current + 1), []);
  const action = usePortalAction(onDone);
  const itemRow = useCallback(
    (item: PortalQueueItem, columns: Column[]) => {
      const page = pageOf(item);
      const cells = visibleCells(columns, {
        since: <RelativeDateCell date={item.since} />,
        kind: <TableRowCell>{queueKindText(item.kind)}</TableRowCell>,
        title: <TitleCell item={item} />,
        who: <WhoCell item={item} />,
        actions: <ItemActions item={item} action={action} />,
      });

      return page ? (
        <PageRow page={page}>{cells}</PageRow>
      ) : (
        <TableRow>{cells}</TableRow>
      );
    },
    [action]
  );

  return (
    <PageContent title={translate('PortalQueue')}>
      <PortalListToolbar name="queue" onRefreshPress={onDone} />

      <PageContentBody>
        <PortalList
          name="queue"
          emptyText={translate('PortalQueueEmpty')}
          round={round}
          renderRow={itemRow}
        />
        <TitleRemovals round={round} />
      </PageContentBody>
    </PageContent>
  );
}

export default QueuePage;
