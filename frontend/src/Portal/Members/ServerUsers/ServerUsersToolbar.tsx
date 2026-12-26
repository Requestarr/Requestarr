import React from 'react';
import PageToolbar from 'Components/Page/Toolbar/PageToolbar';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import PageToolbarSection from 'Components/Page/Toolbar/PageToolbarSection';
import PageToolbarSeparator from 'Components/Page/Toolbar/PageToolbarSeparator';
import { icons } from 'Helpers/Props';
import translate from 'Utilities/String/translate';

// What pressing the button will do, by how many are ticked.
function linkLabel(count: number) {
  if (count === 0) {
    return translate('PortalLinkAccounts');
  }

  return count === 1
    ? translate('PortalLinkAccount')
    : translate('PortalLinkAccountsCount', { count });
}

interface ServerUsersToolbarProps {
  server: string;
  confirmed: number;
  isRefreshing: boolean;
  isLinking: boolean;
  onRefreshPress: () => void;
  onLinkPress: () => void;
}

// As the Onboard page's toolbar: read the list again, then what's done to the picks.
function ServerUsersToolbar(props: ServerUsersToolbarProps) {
  return (
    <PageToolbar>
      <PageToolbarSection>
        <PageToolbarButton
          label={translate('PortalRefreshFromServer', { server: props.server })}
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
      </PageToolbarSection>
    </PageToolbar>
  );
}

export default ServerUsersToolbar;
