import React from 'react';
import Link from 'Components/Link/Link';
import Tooltip from 'Components/Tooltip/Tooltip';
import { icons, kinds, tooltipPositions } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import HeaderLabel from '../Components/Details/HeaderLabel';
import styles from '../Portal.css';

// The title's page on its database, by the name its address has in it.
const SITES: [string, string][] = [
  ['thetvdb', 'PortalOnTvdb'],
  ['musicbrainz', 'PortalOnMusicBrainz'],
];

function siteText(page: string) {
  const site = SITES.find(([address]) => page.includes(address));

  return translate(site ? site[1] : 'PortalOnTmdb');
}

// A details page header's Links chip, with the title's page on hover, as Sonarr main's SeriesDetailsLinks lists a
// series' sites.
function TitleLinksLabel({ page }: { page: string }) {
  return (
    <Tooltip
      anchor={
        <HeaderLabel iconName={icons.EXTERNAL_LINK}>
          {translate('PortalLinks')}
        </HeaderLabel>
      }
      tooltip={
        <div className={styles.links}>
          <Link to={page}>{siteText(page)}</Link>
        </div>
      }
      kind={kinds.INVERSE}
      position={tooltipPositions.BOTTOM}
    />
  );
}

export default TitleLinksLabel;
