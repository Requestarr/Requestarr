import React, { useCallback, useState } from 'react';
import FieldSet from 'Components/FieldSet';
import Button from 'Components/Link/Button';
import Link from 'Components/Link/Link';
import TableRowCell from 'Components/Table/Cells/TableRowCell';
import Column from 'Components/Table/Column';
import Table from 'Components/Table/Table';
import TableBody from 'Components/Table/TableBody';
import { sizes } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import PageRow from '../../Components/PageRow';
import { PortalServerUsers } from '../../PortalTypes';
import MediaAccountModal from '../MediaAccount/MediaAccountModal';
import styles from './ServerUsersTable.css';

const COLUMNS: Column[] = [
  {
    name: 'member',
    label: () => translate('PortalDiscordMember'),
    isVisible: true,
  },
  { name: 'actions', label: '', isVisible: true },
];

type Member = PortalServerUsers['members'][number];

interface MemberRowProps {
  member: Member;
  server: string;
  onLinkPress: (memberId: number) => void;
}

function MemberRow({ member, server, onLinkPress }: MemberRowProps) {
  const onPress = useCallback(
    () => onLinkPress(member.id),
    [member, onLinkPress]
  );
  const page = `/members/${member.id}`;

  return (
    <PageRow page={page}>
      <TableRowCell>
        <Link to={page}>{member.name}</Link>
      </TableRowCell>
      <TableRowCell className={styles.actions}>
        <Button size={sizes.SMALL} onPress={onPress}>
          {translate('PortalLinkServer', { server })}
        </Button>
      </TableRowCell>
    </PageRow>
  );
}

interface UnlinkedMembersProps {
  list: PortalServerUsers;

  // The member picked for each account above.
  picks: Record<number, number | null>;
  onLinked: () => void;
}

// The members with no account who aren't picked for one above, so every member is somewhere on the page; each opens the
// window their own page has.
function UnlinkedMembers({ list, picks, onLinked }: UnlinkedMembersProps) {
  const [linking, setLinking] = useState<number>();
  const onModalClose = useCallback(() => setLinking(undefined), []);
  const picked = new Set(Object.values(picks));
  const members = list.members.filter((m) => !picked.has(m.id));
  const { server } = list;

  if (!members.length) {
    return null;
  }

  return (
    <div className={styles.linked}>
      <FieldSet legend={translate('PortalMembersWithoutAccount', { server })}>
        <Table columns={COLUMNS}>
          <TableBody>
            {members.map((member) => (
              <MemberRow
                key={member.id}
                member={member}
                server={server}
                onLinkPress={setLinking}
              />
            ))}
          </TableBody>
        </Table>
      </FieldSet>

      <MediaAccountModal
        isOpen={linking !== undefined}
        memberId={linking ?? 0}
        onDone={onLinked}
        onModalClose={onModalClose}
      />
    </div>
  );
}

export default UnlinkedMembers;
