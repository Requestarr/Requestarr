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
import DownloadsSwitch from './DownloadsSwitch';
import ServerAccount from './ServerAccount';
import { Downloads } from './useDownloads';
import styles from './ServerUsersTable.css';

// One of the server's users as a row: Servarr's select state keys rows by a number.
export type Row = Omit<PortalServerUser, 'id'> & {
  id: number;
  shareId: string;
};

const NOBODY = 'none';

// How the suggested member was found.
const TAGS = {
  same: { kind: kinds.SUCCESS, label: 'PortalMatchSame' },
  close: { kind: kinds.WARNING, label: 'PortalMatchClose' },
  none: { kind: kinds.DEFAULT, label: 'PortalMatchNone' },
} as const;

function columns({ server, offersDownloads }: PortalServerUsers): Column[] {
  return [
    {
      name: 'user',
      label: () => translate('PortalServerAccount', { server }),
      isVisible: true,
    },
    {
      name: 'member',
      label: () => translate('PortalDiscordMember'),
      isVisible: true,
    },
    {
      name: 'downloads',
      label: () => translate('PortalDownloads'),
      isVisible: offersDownloads,
    },
  ];
}

// The owner has every library and no share of their own to change.
function DownloadsCell({ row, downloads }: { row: Row; downloads: Downloads }) {
  return (
    <TableRowCell>
      {row.ownsServer ? (
        translate('PortalDownloadsOwner')
      ) : (
        <DownloadsSwitch
          downloads={downloads}
          shareId={row.shareId}
          allowed={row.downloads}
        />
      )}
    </TableRowCell>
  );
}

interface RowProps {
  row: Row;

  // Null where the server has no download setting.
  downloads: Downloads | null;
  picked: number | null;
  choices: { key: string; value: string }[];
  onPick: (rowId: number, memberId: number | null) => void;
}

function UserRow({ row, downloads, picked, choices, onPick }: RowProps) {
  const tag = TAGS[row.match];
  const onChange = useCallback(
    ({ value }: { value: string }) =>
      onPick(row.id, value === NOBODY ? null : Number(value)),
    [row.id, onPick]
  );

  return (
    <TableRow>
      <SelectCell id={row.id} />
      <TableRowCell>
        <ServerAccount {...row}>
          {/* About the suggestion: the admin's own pick needs none. */}
          {picked === (row.memberId ?? null) && (
            <Label kind={tag.kind}>{translate(tag.label)}</Label>
          )}
        </ServerAccount>
      </TableRowCell>
      <TableRowCell className={styles.member}>
        <SelectInput
          name={`member-${row.id}`}
          value={picked === null ? NOBODY : String(picked)}
          values={choices}
          onChange={onChange}
        />
      </TableRowCell>
      {downloads && <DownloadsCell row={row} downloads={downloads} />}
    </TableRow>
  );
}

// Someone the server gives no name for: what's known of them, and nothing to link.
function UnnamedRow({ row, downloads }: Pick<RowProps, 'row' | 'downloads'>) {
  return (
    <TableRow>
      <SelectCell id={row.id} isDisabled={true} />
      <TableRowCell>{row.unnamed}</TableRowCell>
      <TableRowCell />
      {downloads && <DownloadsCell row={row} downloads={downloads} />}
    </TableRow>
  );
}

interface ServerUsersTableProps {
  list: PortalServerUsers;
  rows: Row[];
  downloads: Downloads;
  picks: Record<number, number | null>;
  onPick: (rowId: number, memberId: number | null) => void;
}

// The server's unlinked users, as Sonarr's Library Import lists folders: a box, the item, and a picker for its match.
function ServerUsersTable({
  list,
  rows,
  downloads,
  picks,
  onPick,
}: ServerUsersTableProps) {
  const offered = list.offersDownloads ? downloads : null;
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
      columns={columns(list)}
      onSelectAllChange={onSelectAllChange}
    >
      <TableBody>
        {rows.map((row) =>
          row.unnamed ? (
            <UnnamedRow key={row.id} row={row} downloads={offered} />
          ) : (
            <UserRow
              key={row.id}
              row={row}
              downloads={offered}
              picked={picks[row.id] ?? null}
              choices={choices}
              onPick={onPick}
            />
          )
        )}
      </TableBody>
    </Table>
  );
}

export default ServerUsersTable;
