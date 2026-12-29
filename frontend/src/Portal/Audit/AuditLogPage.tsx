import React, { useCallback, useState } from 'react';
import TextInput from 'Components/Form/TextInput';
import Button from 'Components/Link/Button';
import Link from 'Components/Link/Link';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import RelativeDateCell from 'Components/Table/Cells/RelativeDateCell';
import TableRowCell from 'Components/Table/Cells/TableRowCell';
import Column from 'Components/Table/Column';
import TableRow from 'Components/Table/TableRow';
import { kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import PortalList, { visibleCells } from '../Components/PortalList';
import PortalListFilterMenu from '../Components/PortalListFilterMenu';
import PortalListToolbar from '../Components/PortalListToolbar';
import { libraryPath } from '../Library/libraryText';
import { PortalAuditEntry } from '../PortalTypes';
import styles from '../Portal.css';

const FILTERS = ['member', 'title', 'action', 'from', 'to'] as const;

type Filters = Record<(typeof FILTERS)[number], string>;

// From and To are the admin's own days: from the start of From to the end of To where they are, as moments.
function asSent(filters: Filters): Filters {
  const midnight = (day: string, plusDays: number) => {
    const date = new Date(`${day}T00:00`);
    date.setDate(date.getDate() + plusDays);
    return date.toISOString();
  };

  return {
    ...filters,
    from: filters.from && midnight(filters.from, 0),
    to: filters.to && midnight(filters.to, 1),
  };
}

// The one list its Filter menu filters.
const HISTORY_LISTS = ['audit'];

const NO_FILTERS: Filters = {
  member: '',
  title: '',
  action: '',
  from: '',
  to: '',
};

function pageOf({ requestId, memberId, library }: PortalAuditEntry) {
  if (requestId) {
    return `/requests/${requestId}`;
  }

  if (memberId) {
    return `/members/${memberId}`;
  }

  return library ? libraryPath(library) : null;
}

function About({ entry }: { entry: PortalAuditEntry }) {
  const page = pageOf(entry);

  return page ? <Link to={page}>{entry.about}</Link> : <>{entry.about ?? ''}</>;
}

function entryRow(entry: PortalAuditEntry, columns: Column[]) {
  return (
    <TableRow>
      {visibleCells(columns, {
        at: <RelativeDateCell date={entry.at} />,
        what: <TableRowCell>{entry.what}</TableRowCell>,
        who: <TableRowCell>{entry.who}</TableRowCell>,
        detail: <TableRowCell>{entry.detail ?? ''}</TableRowCell>,
        about: (
          <TableRowCell>
            <About entry={entry} />
          </TableRowCell>
        ),
      })}
    </TableRow>
  );
}

// History: everything Requestarr recorded (its audit log), newest first, a page at a time, as Sonarr's Activity, then
// History: find it by member, title, action and day, and pick Settings changes in its Filter menu.
function AuditLogPage() {
  const [typed, setTyped] = useState(NO_FILTERS);
  const [applied, setApplied] = useState(NO_FILTERS);
  const query = Object.fromEntries(
    Object.entries(asSent(applied)).filter(([, value]) => value)
  );

  const onChange = useCallback(
    ({ name, value }: { name: string; value: string }) => {
      setTyped((current) => ({ ...current, [name]: value }));
    },
    []
  );
  // Refreshing, or searching again with the same filters, reads the log again.
  const [reads, setReads] = useState(0);
  const onRefreshPress = useCallback(
    () => setReads((current) => current + 1),
    []
  );
  const onSearchPress = useCallback(() => {
    setApplied(typed);
    onRefreshPress();
  }, [typed, onRefreshPress]);

  return (
    <PageContent title={translate('History')}>
      <PortalListToolbar name="audit" onRefreshPress={onRefreshPress}>
        <PortalListFilterMenu lists={HISTORY_LISTS} />
      </PortalListToolbar>

      <PageContentBody>
        <div className={styles.filters}>
          {FILTERS.map((name) => (
            <label key={name} className={styles.filter}>
              <span className={styles.filterLabel}>
                {translate(
                  `PortalAuditFilter${name[0].toUpperCase()}${name.slice(1)}`
                )}
              </span>
              <TextInput
                type={name === 'from' || name === 'to' ? 'date' : 'text'}
                name={name}
                value={typed[name]}
                onChange={onChange}
              />
            </label>
          ))}
          <Button kind={kinds.PRIMARY} onPress={onSearchPress}>
            {translate('Search')}
          </Button>
        </div>
        <PortalList
          name="audit"
          query={query}
          emptyText={translate('PortalNothingFound')}
          noMatchText={translate('PortalNothingFound')}
          round={reads}
          renderRow={entryRow}
        />
      </PageContentBody>
    </PageContent>
  );
}

export default AuditLogPage;
