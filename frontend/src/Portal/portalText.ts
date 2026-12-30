import moment from 'moment';
import { icons } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import {
  AccessState,
  ContentType,
  MemberStatus,
  PortalAccess,
  PortalMember,
  PortalPerson,
  PortalRequest,
  RequestStatus,
} from './PortalTypes';

// The portal's words for what the API sends as codes, the same words Discord's cards use.
const CONTENT_TYPES: Record<ContentType, string> = {
  movie: 'PortalMovie',
  tv: 'PortalTv',
  music: 'PortalMusic',
  comic: 'PortalComic',
  book: 'PortalBook',
};

const ACCESS: Record<AccessState, string> = {
  off: 'PortalAccessOff',
  needsApproval: 'PortalAccessNeedsApproval',
  autoApprove: 'PortalAccessAutoApprove',
};

const MEMBER_STATUS: Record<MemberStatus, string> = {
  active: 'PortalMemberActive',
  suspended: 'PortalMemberSuspended',
  removed: 'PortalMemberRemoved',
  imported: 'PortalMemberImported',
  importedLeft: 'PortalMemberImportedLeft',
  importedElsewhere: 'PortalMemberImportedElsewhere',
};

const IMPORTED: MemberStatus[] = [
  'imported',
  'importedLeft',
  'importedElsewhere',
];

// Known only from an import: no role, channel or access until onboarded.
export function isImported(status: MemberStatus) {
  return IMPORTED.includes(status);
}

const QUEUE_KINDS: Record<string, string> = {
  request: 'PortalQueueRequest',
  trouble: 'PortalQueueTrouble',
  mediaServerLink: 'PortalQueueMediaServerLink',
  instanceDown: 'PortalQueueInstanceDown',
  noAllOther: 'PortalQueueNoAllOther',
  removal: 'PortalQueueRemoval',
  deleteByHand: 'PortalQueueDeleteByHand',
  accessRequest: 'PortalQueueAccessRequest',
  languageSwitch: 'PortalQueueLanguageSwitch',
  qualitySwitch: 'PortalQueueQualitySwitch',
  upgradeAsk: 'PortalQueueUpgradeAsk',
};

function capitalised(code: string) {
  return code.charAt(0).toUpperCase() + code.slice(1);
}

export function contentTypeText(type: ContentType) {
  return translate(CONTENT_TYPES[type]);
}

// What one title is: "Movie".
export function titleTypeText(type: ContentType) {
  return type === 'movie'
    ? translate('PortalTypeMovie')
    : contentTypeText(type);
}

export function accessStateText(state: AccessState) {
  return translate(ACCESS[state]);
}

// "Movies 80 · TV 21": how many of a member's requests are of each type.
export function byTypeText(member: PortalMember) {
  return member.byType
    .map((t) => `${contentTypeText(t.contentType)} ${t.count}`)
    .join(' · ');
}

export function memberStatusText(status: MemberStatus) {
  return translate(MEMBER_STATUS[status]);
}

export function queueKindText(kind: string) {
  return QUEUE_KINDS[kind] ? translate(QUEUE_KINDS[kind]) : kind;
}

export function statusText(status: RequestStatus) {
  return translate(`PortalStatus${capitalised(status)}`);
}

// "Approved", or while Sonarr or Radarr has it, "Approved: downloading".
export function requestStatusText(request: PortalRequest) {
  const status = statusText(request.status);
  const hasProgress =
    request.status === 'approved' && request.progress !== 'none';

  return hasProgress
    ? `${status}: ${translate(
        `PortalProgress${capitalised(request.progress)}`
      )}`
    : status;
}

export function removalStatusText(status: string) {
  return translate(`PortalRemoval${capitalised(status)}`);
}

// "Needs approval, 3 every 7 days" or "Off".
export function accessText(access: PortalAccess) {
  const level = accessStateText(access.state);

  if (access.state === 'off' || access.quotaLimit == null) {
    return level;
  }

  const limit = translate('PortalLimit', {
    limit: access.quotaLimit,
    days: access.quotaDays ?? 0,
  });

  return `${level}, ${limit}`;
}

// "Dark Matter (2024)": some titles already end with their year, as Sonarr and Radarr name them.
const ENDS_IN_YEAR = /\(\d{4}\)\s*$/;

export function titleText(request: { title: string; year: number | null }) {
  return request.year && !ENDS_IN_YEAR.test(request.title)
    ? `${request.title} (${request.year})`
    : request.title;
}

// A request's requester by name; a library show recorded with none is "Not requested".
export function requesterText(requester: PortalPerson | null) {
  if (!requester) {
    return translate('PortalNotRequested');
  }

  return requester.name ?? translate('PortalUnknownMember');
}

export function seasonsText(seasons: number[]) {
  if (!seasons.length) {
    return '';
  }

  return seasons.length === 1
    ? translate('PortalSeason', { season: seasons[0] })
    : translate('PortalSeasonsList', { seasons: seasons.join(', ') });
}

// What a request or removal covers: an artist's albums by name, else a show's seasons.
export function partsText(item: { parts?: string | null; seasons: number[] }) {
  return item.parts ?? seasonsText(item.seasons);
}

// The icon for a type, as Sonarr's and Lidarr's own pages use.
export function contentTypeIcon(contentType: ContentType) {
  if (contentType === 'tv') {
    return icons.TV;
  }

  return contentType === 'music' ? icons.AUDIO : icons.FILM;
}

// Requestarr answers in Discord's words, with Discord's markup: bold, commands, mentions and times. In the web app
// those are plain text and a readable time.
export function plainText(discord: string) {
  return discord
    .replace(/<t:(\d+)(:[a-zA-Z])?>/g, (_, seconds: string) =>
      moment.unix(Number(seconds)).format('MMMM D, YYYY, h:mma')
    )
    .replace(/\*\*(.+?)\*\*/g, '$1')
    .replace(/`(.+?)`/g, '$1')
    .replace(/<(\/[^:>]+):\d+>/g, '$1')
    .replace(/<#\d+>/g, translate('PortalTheirChannel'))
    .replace(/<@!?\d+>\s*/g, '');
}
