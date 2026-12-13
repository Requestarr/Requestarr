import React, { useCallback } from 'react';
import { useSelect } from 'App/SelectContext';
import SelectInput from 'Components/Form/SelectInput';
import Label from 'Components/Label';
import TableRowCell from 'Components/Table/Cells/TableRowCell';
import Column from 'Components/Table/Column';
import Table from 'Components/Table/Table';
import TableBody from 'Components/Table/TableBody';
import TableRow from 'Components/Table/TableRow';
import { kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import SelectCell from '../../Components/Select/SelectCell';
import { PortalServerUser, PortalServerUsers } from '../../PortalTypes';
import styles from './ServerUsersTable.css';

// One of the server's users as a row: Servarr's select state keys rows by a number.
export type Row = Omit<PortalServerUser, 'id'> & {
  id: number;
  shareId: string;
};

const NOBODY = 'none';

// Why the member in the picker is there: the suggestion's reason, or the admin's own pick.
const TAGS = {
  same: { kind: kinds.SUCCESS, label: 'PortalMatchSame' },
  close: { kind: kinds.WARNING, label: 'PortalMatchClose' },
  picked: { kind: kinds.INFO, label: 'PortalMatchPicked' },
  none: { kind: kinds.DEFAULT, label: 'PortalMatchNone' },
} as const;

function tagFor(row: Row, picked: number | null) {
  if (picked === null) {
    return TAGS.none;
  }

  return picked === row.memberId ? TAGS[row.match] : TAGS.picked;
}

function columns(server: string): Column[] {
  return [
    {
      name: 'user',
      label: () => translate('PortalServerUser', { server }),
      isVisible: true,
    },
    { name: 'member', label: () => translate('PortalMember'), isVisible: true },
    { name: 'match', label: () => translate('PortalMatch'), isVisible: true },
  ];
}

interface RowProps {
  row: Row;
  picked: number | null;
  choices: { key: string; value: string }[];
  onPick: (rowId: number, memberId: number | null) => void;
}

function UserRow({ row, picked, choices, onPick }: RowProps) {
  const tag = tagFor(row, picked);
  const onChange = useCallback(
    ({ value }: { value: string }) =>
      onPick(row.id, value === NOBODY ? null : Number(value)),
    [row.id, onPick]
  );

  return (
    <TableRow>
      <SelectCell id={row.id} />
      <TableRowCell>
        {row.username || row.email}
        {row.username && row.email ? <div>{row.email}</div> : null}
      </TableRowCell>
      <TableRowCell className={styles.member}>
        <SelectInput
          name={`member-${row.id}`}
          value={picked === null ? NOBODY : String(picked)}
          values={choices}
          onChange={onChange}
        />
      </TableRowCell>
      <TableRowCell>
        <Label kind={tag.kind}>{translate(tag.label)}</Label>
      </TableRowCell>
    </TableRow>
  );
}

interface ServerUsersTableProps {
  list: PortalServerUsers;
  rows: Row[];
  picks: Record<number, number | null>;
  onPick: (rowId: number, memberId: number | null) => void;
}

// The server's unlinked users, as Sonarr's Library Import lists folders: a box, the item, and a picker for its match.
function ServerUsersTable({
  list,
  rows,
  picks,
  onPick,
}: ServerUsersTableProps) {
  const [{ allSelected, allUnselected }, selectDispatch] = useSelect();
  const choices = [
    { key: NOBODY, value: translate('None') },
    ...list.members.map((m) => ({ key: String(m.id), value: m.name })),
  ];
  const onSelectAllChange = useCallback(
    ({ value }: { value: boolean }) =>
      selectDispatch({ type: value ? 'selectAll' : 'unselectAll' }),
    [selectDispatch]
  );

  return (
    <Table
      selectAll={true}
      allSelected={allSelected}
      allUnselected={allUnselected}
      columns={columns(list.server)}
      onSelectAllChange={onSelectAllChange}
    >
      <TableBody>
        {rows.map((row) => (
          <UserRow
            key={row.id}
            row={row}
            picked={picks[row.id] ?? null}
            choices={choices}
            onPick={onPick}
          />
        ))}
      </TableBody>
    </Table>
  );
}

export default ServerUsersTable;
