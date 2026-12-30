import React, { useCallback, useState } from 'react';
import PageToolbar from 'Components/Page/Toolbar/PageToolbar';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import PageToolbarSection from 'Components/Page/Toolbar/PageToolbarSection';
import PageToolbarSeparator from 'Components/Page/Toolbar/PageToolbarSeparator';
import { icons } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import { PortalServerUsers } from '../../PortalTypes';
import TurnOffDownloads from './TurnOffDownloads';
import { Downloads } from './useDownloads';
import styles from './ServerUsersToolbar.css';

// What pressing the button will do, by how many are ticked.
function linkLabel(count: number) {
  if (count === 0) {
    return translate('PortalLinkAccounts');
  }

  return count === 1
    ? translate('PortalLinkAccount')
    : translate('PortalLinkAccountsCount', { count });
}

// How many people may download now, linked or not.
function countAllowed({ users, linked }: PortalServerUsers) {
  return [...users, ...linked].filter((account) => account.downloads).length;
}

interface ServerUsersToolbarProps {
  list: PortalServerUsers;
  downloads: Downloads;
  confirmed: number;
  isRefreshing: boolean;
  isLinking: boolean;
  onRefreshPress: () => void;
  onLinkPress: () => void;
}

// As the Onboard page's toolbar: read the list again, then what's done to the picks, and to everyone.
function ServerUsersToolbar(props: ServerUsersToolbarProps) {
  const { list, downloads } = props;
  const { isBusy, turnOffForEveryone } = downloads;
  const [isAsking, setIsAsking] = useState(false);
  const count = countAllowed(list);
  const onTurnOffPress = useCallback(() => setIsAsking(true), []);
  const onCancel = useCallback(() => setIsAsking(false), []);
  const onConfirm = useCallback(() => {
    setIsAsking(false);
    turnOffForEveryone();
  }, [turnOffForEveryone]);

  return (
    <PageToolbar>
      <PageToolbarSection>
        <PageToolbarButton
          label={translate('PortalRefreshFromServer', {
            server: list.server,
          })}
          iconName={icons.REFRESH}
          spinningName={icons.REFRESH}
          isSpinning={props.isRefreshing}
          onPress={props.onRefreshPress}
        />

        <PageToolbarSeparator />

        <PageToolbarButton
          label={linkLabel(props.confirmed)}
          iconName={icons.CHECK}
          spinningName={icons.REFRESH}
          isSpinning={props.isLinking}
          isDisabled={props.confirmed === 0 || props.isLinking}
          onPress={props.onLinkPress}
        />

        {list.offersDownloads && <PageToolbarSeparator />}

        {list.offersDownloads && (
          <PageToolbarButton
            className={styles.turnOff}
            label={translate('PortalDownloadsTurnOff')}
            iconName={icons.BLOCKLIST}
            isDisabled={count === 0 || isBusy}
            onPress={onTurnOffPress}
          />
        )}
      </PageToolbarSection>

      <TurnOffDownloads
        isOpen={isAsking}
        count={count}
        onConfirm={onConfirm}
        onCancel={onCancel}
      />
    </PageToolbar>
  );
}

export default ServerUsersToolbar;
