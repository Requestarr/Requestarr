import React, { useCallback, useState } from 'react';
import FieldSet from 'Components/FieldSet';
import Button from 'Components/Link/Button';
import Link from 'Components/Link/Link';
import TableRowCell from 'Components/Table/Cells/TableRowCell';
import Column from 'Components/Table/Column';
import Table from 'Components/Table/Table';
import TableBody from 'Components/Table/TableBody';
import { kinds, sizes } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import PageRow from '../../Components/PageRow';
import { MediaServerLink, PortalServerUsers } from '../../PortalTypes';
import { PortalAction } from '../../usePortalAction';
import UnlinkModal from '../MediaAccount/UnlinkModal';
import ChangeLinkModal from './ChangeLinkModal';
import DownloadsSwitch from './DownloadsSwitch';
import ServerAccount from './ServerAccount';
import { Downloads } from './useDownloads';
import styles from './ServerUsersTable.css';

function columns({ server, offersDownloads }: PortalServerUsers): Column[] {
  return [
    {
      name: 'account',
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
    { name: 'actions', label: '', isVisible: true },
  ];
}

interface LinkedRowProps {
  link: MediaServerLink;

  // Null where the server has no download setting.
  downloads: Downloads | null;
  isBusy: boolean;
  onChangePress: (link: MediaServerLink) => void;
  onUnlinkPress: (link: MediaServerLink) => void;
}

function LinkedRow(props: LinkedRowProps) {
  const { link, downloads, isBusy, onChangePress, onUnlinkPress } = props;
  const onChange = useCallback(
    () => onChangePress(link),
    [link, onChangePress]
  );
  const onUnlink = useCallback(
    () => onUnlinkPress(link),
    [link, onUnlinkPress]
  );
  const page = `/members/${link.memberId}`;

  return (
    <PageRow page={page}>
      <TableRowCell>
        {link.owner ? (
          <ServerAccount {...link.owner} ownsServer={true} />
        ) : (
          link.account
        )}
      </TableRowCell>
      <TableRowCell>
        <Link to={page}>{link.member}</Link>
      </TableRowCell>
      {downloads && (
        <TableRowCell>
          {link.owner ? (
            translate('PortalDownloadsOwner')
          ) : (
            <DownloadsSwitch
              downloads={downloads}
              shareId={link.shareId}
              allowed={link.downloads}
            />
          )}
        </TableRowCell>
      )}
      <TableRowCell className={styles.actions}>
        <Button size={sizes.SMALL} isDisabled={isBusy} onPress={onChange}>
          {translate('PortalChangeLink')}
        </Button>
        <Button
          className={styles.unlink}
          kind={kinds.DANGER}
          size={sizes.SMALL}
          isDisabled={isBusy}
          onPress={onUnlink}
        >
          {translate('PortalUnlink')}
        </Button>
      </TableRowCell>
    </PageRow>
  );
}

interface LinkedUsersProps {
  list: PortalServerUsers;
  action: PortalAction;
  downloads: Downloads;
}

// Everyone linked, below the ones to match: whose account each is, to change or undo.
function LinkedUsers({ list, action, downloads }: LinkedUsersProps) {
  const [changing, setChanging] = useState<MediaServerLink>();
  const [unlinking, setUnlinking] = useState<MediaServerLink>();
  const { act, isBusy } = action;
  const onChangeClose = useCallback(() => setChanging(undefined), []);
  const onUnlinkCancel = useCallback(() => setUnlinking(undefined), []);
  const onChangeSave = useCallback(
    (memberId: number) => {
      act(`members/${changing?.memberId}/media-link/move`, { memberId });
      setChanging(undefined);
    },
    [act, changing]
  );
  const onUnlinkConfirm = useCallback(() => {
    act(`members/${unlinking?.memberId}/media-link`, undefined, 'DELETE');
    setUnlinking(undefined);
  }, [act, unlinking]);

  if (!list.linked.length) {
    return null;
  }

  return (
    <div className={styles.linked}>
      <FieldSet legend={translate('PortalLinked')}>
        <Table columns={columns(list)}>
          <TableBody>
            {list.linked.map((link) => (
              <LinkedRow
                key={link.memberId}
                link={link}
                downloads={list.offersDownloads ? downloads : null}
                isBusy={isBusy}
                onChangePress={setChanging}
                onUnlinkPress={setUnlinking}
              />
            ))}
          </TableBody>
        </Table>
      </FieldSet>

      <ChangeLinkModal
        link={changing}
        members={list.members}
        onSave={onChangeSave}
        onModalClose={onChangeClose}
      />
      <UnlinkModal
        server={list.server}
        link={unlinking}
        onConfirm={onUnlinkConfirm}
        onCancel={onUnlinkCancel}
      />
    </div>
  );
}

export default LinkedUsers;
