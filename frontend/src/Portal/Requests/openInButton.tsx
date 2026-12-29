import React from 'react';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import { icons } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import { OpenProblem, PortalMedia } from '../PortalTypes';

// Why a title can't be opened in its app, as its button's tooltip.
const OPEN_PROBLEMS: Record<OpenProblem, string> = {
  notAdded: 'PortalOpenNotAdded',
  removed: 'PortalOpenRemoved',
  noAddress: 'PortalOpenNoAddress',
  noPage: 'PortalOpenNoPage',
};

// "Open in Sonarr": the title's page there, or why there's none. An element rather than a component: the toolbar section
// lays out its buttons by their own props.
function openInButton(media?: PortalMedia) {
  if (!media?.openIn) {
    return null;
  }

  const app = media.openIn;
  const label = translate('PortalOpenIn', { app });

  return (
    <PageToolbarButton
      key="openIn"
      label={label}
      iconName={icons.EXTERNAL_LINK}
      to={media.openUrl ?? undefined}
      title={
        media.openProblem
          ? translate(OPEN_PROBLEMS[media.openProblem], { app })
          : label
      }
      isDisabled={!media.openUrl}
    />
  );
}

export default openInButton;
