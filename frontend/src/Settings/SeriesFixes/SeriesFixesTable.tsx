import React from 'react';
import Label from 'Components/Label';
import Link from 'Components/Link/Link';
import TableRowCell from 'Components/Table/Cells/TableRowCell';
import Column from 'Components/Table/Column';
import Table from 'Components/Table/Table';
import TableBody from 'Components/Table/TableBody';
import TableRow from 'Components/Table/TableRow';
import { kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import ruleText from './ruleText';
import { SeriesFixEntry } from './seriesFixTypes';

function column(name: string, label: string): Column {
  return { name, label: () => translate(label), isVisible: true };
}

const COLUMNS = [
  column('name', 'SeriesFixName'),
  column('description', 'SeriesFixDescription'),
  column('app', 'SeriesFixApp'),
  column('rule', 'SeriesFixRule'),
  column('uses', 'SeriesFixUsedBy'),
];

// Each request using the fix, by its title, linked to its page.
function UsesCell({ fix }: { fix: SeriesFixEntry }) {
  return (
    <TableRowCell>
      {fix.uses.map((use, index) => (
        <React.Fragment key={use.requestId}>
          {index > 0 && ', '}
          <Link to={`/requests/${use.requestId}`}>{use.label}</Link>
        </React.Fragment>
      ))}
    </TableRowCell>
  );
}

function SeriesFixRow({ fix }: { fix: SeriesFixEntry }) {
  return (
    <TableRow>
      <TableRowCell>
        {fix.name}
        {fix.added && (
          <Label kind={kinds.INFO}>{translate('SeriesFixAddedHere')}</Label>
        )}
      </TableRowCell>
      <TableRowCell>{fix.description}</TableRowCell>
      <TableRowCell>{fix.app}</TableRowCell>
      <TableRowCell>{ruleText(fix)}</TableRowCell>
      <UsesCell fix={fix} />
    </TableRow>
  );
}

// Every fix Requestarr comes with, and those added here before they shipped, read-only, as Sonarr lists its release
// profiles: what each is, its terms as one phrase, and the requests using it.
function SeriesFixesTable({ fixes }: { fixes: SeriesFixEntry[] }) {
  return (
    <Table columns={COLUMNS}>
      <TableBody>
        {fixes.map((fix) => (
          <SeriesFixRow key={`${fix.app}-${fix.externalId}`} fix={fix} />
        ))}
      </TableBody>
    </Table>
  );
}

export default SeriesFixesTable;
