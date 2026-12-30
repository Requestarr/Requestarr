import formatBytes from 'Utilities/Number/formatBytes';
import translate from 'Utilities/String/translate';
import { seasonsText } from '../portalText';
import {
  ContentType,
  PortalDownloaded,
  PortalServerLook,
} from '../PortalTypes';

// Where a title is, or a route's names for that.
interface TitlePlace {
  instanceId: number | string;
  itemId: number | string;
}

// A library title's own page, which goes on to its request's page once it has one.
export function libraryPath({ instanceId, itemId }: TitlePlace) {
  return `/requests/not-requested/${instanceId}/${itemId}`;
}

// The title in the API.
export function libraryApi({ instanceId, itemId }: TitlePlace) {
  return `library/${instanceId}/${itemId}`;
}

// "1 episode", "26 episodes"; nothing for none.
function countText(key: string, count: number) {
  return count ? translate(count === 1 ? key : `${key}s`, { count }) : '';
}

// "WEBDL-1080p · 45.2 GiB · Seasons 1, 2 · 26 episodes", or "Nothing yet".
export function downloadedText(
  contentType: ContentType,
  downloaded: PortalDownloaded | null
) {
  if (!downloaded) {
    return translate('PortalNothingYet');
  }

  const { quality, isMixed, size, seasons, albums, parts } = downloaded;

  return [
    quality && isMixed ? translate('PortalMostly', { quality }) : quality,
    formatBytes(size),
    seasonsText(seasons),
    countText('PortalCountAlbum', albums),
    countText(
      contentType === 'music' ? 'PortalCountTrack' : 'PortalCountEpisode',
      parts
    ),
  ]
    .filter(Boolean)
    .join(' · ');
}

// What the media server shows for the title, or why that can't be said.
export function serverLookText({ look, problem }: PortalServerLook) {
  if (!look) {
    return problem ?? translate('PortalServerNoAnswer');
  }

  switch (look.state) {
    case 'right':
      return translate('PortalServerRight');
    case 'someMissing':
      return translate('PortalServerSomeMissing', { count: look.missing });
    case 'asAnother':
      return look.as
        ? translate('PortalServerAsAnother', { title: look.as })
        : translate('PortalServerNoDetails');
    case 'holdsAnothers':
      return translate('PortalServerHoldsAnothers', { title: look.as ?? '' });
    default:
      return translate('PortalServerMissing');
  }
}
