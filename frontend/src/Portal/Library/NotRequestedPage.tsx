import React, { useCallback, useState } from 'react';
import { useSelector } from 'react-redux';
import AppState from 'App/State/AppState';
import Alert from 'Components/Alert';
import Label from 'Components/Label';
import Link from 'Components/Link/Link';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import RelativeDateCell from 'Components/Table/Cells/RelativeDateCell';
import TableRowCell from 'Components/Table/Cells/TableRowCell';
import Column from 'Components/Table/Column';
import { kinds } from 'Helpers/Props';
import formatBytes from 'Utilities/Number/formatBytes';
import translate from 'Utilities/String/translate';
import PageRow from '../Components/PageRow';
import PortalList, { visibleCells } from '../Components/PortalList';
import PortalListFilterMenu from '../Components/PortalListFilterMenu';
import PortalListToolbar from '../Components/PortalListToolbar';
import { titleTypeText } from '../portalText';
import { PortalNotRequested } from '../PortalTypes';
import { libraryPath } from './libraryText';

const LIST = 'notRequested';
const LISTS = [LIST];

// The API leaves out what there's none of.
function sizeText(downloaded?: number) {
  if (downloaded === undefined) {
    return translate('PortalNothingYet');
  }

  // There's something, but its app hasn't said how much since the update that asks.
  return downloaded ? formatBytes(downloaded) : translate('Yes');
}

function titleRow(title: PortalNotRequested, columns: Column[]) {
  const page = libraryPath(title);

  return (
    <PageRow page={page}>
      {visibleCells(columns, {
        title: (
          <TableRowCell>
            <Link to={page}>{title.title}</Link>
          </TableRowCell>
        ),
        contentType: (
          <TableRowCell>
            <Label>{titleTypeText(title.contentType)}</Label>
          </TableRowCell>
        ),
        instance: <TableRowCell>{title.instance}</TableRowCell>,
        downloaded: <TableRowCell>{sizeText(title.downloaded)}</TableRowCell>,
        added: <RelativeDateCell date={title.added ?? undefined} />,
      })}
    </PageRow>
  );
}

// What's in the libraries that nobody requested here, as Sonarr's Wanted lists what's missing: a page at a time, each
// title with a page of its own, where an admin can do something about it.
function NotRequestedPage() {
  const [round, setRound] = useState(0);
  const stillReading = useSelector(
    (state: AppState) => state.portalLists[LIST].stillReading
  );
  const onRefreshPress = useCallback(
    () => setRound((current) => current + 1),
    []
  );

  return (
    <PageContent title={translate('PortalNotRequested')}>
      <PortalListToolbar name={LIST} onRefreshPress={onRefreshPress}>
        <PortalListFilterMenu lists={LISTS} />
      </PortalListToolbar>

      <PageContentBody>
        <PortalList
          name={LIST}
          emptyText={translate('PortalNotRequestedEmpty')}
          noMatchText={translate('PortalNothingFound')}
          notice={
            stillReading?.length ? (
              <Alert kind={kinds.INFO}>
                {translate('PortalNotRequestedReading', {
                  connections: stillReading.join(', '),
                })}
              </Alert>
            ) : undefined
          }
          round={round}
          renderRow={titleRow}
        />
      </PageContentBody>
    </PageContent>
  );
}

export default NotRequestedPage;
