// What /api/v1/portal/... answers (src/NzbDrone.Core/Requestarr/Portal/PortalModels.cs).
export type ContentType = 'movie' | 'tv' | 'music' | 'comic' | 'book';

export type RequestStatus =
  | 'pending'
  | 'approved'
  | 'denied'
  | 'cancelled'
  | 'failed'
  | 'available'
  | 'removed'
  | 'notInLibrary';

type DownloadProgress =
  | 'none'
  | 'downloading'
  | 'stalled'
  | 'failed'
  | 'imported';

export type MemberStatus =
  | 'active'
  | 'suspended'
  | 'removed'
  | 'imported'
  | 'importedLeft'
  | 'importedElsewhere';

export type AccessState = 'off' | 'needsApproval' | 'autoApprove';

export interface PortalPerson {
  id: number;
  name: string | null;
  avatar: string | null;
  handle: string | null;
}

export type OpenProblem = 'notAdded' | 'removed' | 'noAddress' | 'noPage';

// What a request's title is (src/NzbDrone.Core/Requestarr/Portal/PortalModels.cs); values not known are null.
export interface PortalMedia {
  poster?: string | null;
  overview?: string | null;
  inCinemas?: string | null;
  digitalRelease?: string | null;
  physicalRelease?: string | null;
  firstAired?: string | null;
  network?: string | null;
  page?: string | null;

  // The app it opens in, with its page there or why it has none.
  openUrl?: string | null;
  openIn?: string | null;
  openProblem?: OpenProblem | null;
}

export interface PortalRequest {
  id: number;
  title: string;
  year: number | null;
  contentType: ContentType;
  status: RequestStatus;
  progress: DownloadProgress;
  // Null for a library show nobody requested, recorded so members can follow it.
  requester: PortalPerson | null;
  followers: PortalPerson[];
  instanceId: number | null;
  instance: string | null;
  seasons: number[];
  requested: string;
  decided: string | null;
  fulfilled: string | null;
  media?: PortalMedia;

  // What an admin can do to it now, as its page offers; the removal those actions act on, while one is open, and a
  // member's ask to switch its anime show's language, while one waits.
  actions: string[];
  removalId: number | null;
  languageAskId: number | null;

  // A member's ask to lower its artist's quality, while one waits.
  qualityAskId: number | null;

  // Music: the albums asked for, by name, or all of them; null for other types, whose seasons say it.
  parts?: string | null;
}

export interface PortalEvent {
  at: string;
  what: string;
  who: string;
  detail: string | null;
}

export interface PortalRemoval {
  id: number;
  status: string;
  seasons: number[];

  // Music: the albums it takes, by name; null for the whole title and for other types.
  parts?: string | null;
  created: string;
  closed: string | null;
  startedBy: string | null;
  closedBy: string | null;
  keeps: string[];
  isOpen: boolean;

  // A removal of a request Sonarr and Radarr don't have: Force drops it from Requestarr's lists, deleting nothing.
  recordOnly: boolean;
}

// Someone following a request, with when they followed it.
export interface PortalFollower {
  person: PortalPerson;
  followed: string;
}

export interface PortalRequestDetail {
  request: PortalRequest;
  decisionReason: string | null;
  progressDetail: string | null;
  availableSeasons: number[];

  // Music: the albums there so far, by name.
  availableParts?: string | null;
  posterUrl: string | null;
  latestRemoval: PortalRemoval | null;
  timeline: PortalEvent[];
  actions: string[];
  historyTrimmedAfter: string | null;
  followers: PortalFollower[];
  appliedFix: string | null;

  // The version picked on its card (Extended, Director's Cut); left out when nobody picked one.
  version?: string | null;

  // The title's own settings, for its Edit window: its series fix, and an anime show's Dub or Sub; null when it has none.
  seriesFix: PortalSeriesFix | null;
  language: PortalLanguage | null;
}

// A title's series fix: its name and description from the list, and what it requires and keeps out. choice: the
// admin's for the title, left out to follow its connection's (connectionDefault); on: whether it's used now. added:
// an admin added it before fixes shipped, so it can be removed.
export interface PortalSeriesFix {
  name: string;
  description: string;
  mustContain: string[];
  mustNotContain: string[];
  choice?: boolean;
  connectionDefault: boolean;
  on: boolean;
  added: boolean;
}

export type AnimeLanguage = 'dub' | 'sub';

// An anime show's language now, its Sonarr's default, and the admin's choice for the show (left out: the default).
export interface PortalLanguage {
  current: AnimeLanguage;
  default: AnimeLanguage;
  choice?: AnimeLanguage;
}

export interface PortalAccess {
  contentType: ContentType;
  state: AccessState;
  quotaLimit: number | null;
  quotaDays: number | null;
}

export interface PortalMember {
  id: number;
  name: string;
  discordName: string | null;
  discordId: string | null;
  status: MemberStatus;
  added: string;
  access: PortalAccess[];
  requests: number;
  active: number;
  pending: number;
  following: number;
  avatar: string | null;

  // Their Discord profile's banner and accent colour (#RRGGBB), when they have them.
  banner?: string | null;
  accent?: string | null;
  firstRequest: string | null;
  lastRequest: string | null;
  byType: { contentType: ContentType; count: number }[];
  importedRequests: number;

  // Their account on the media server; null while they aren't linked.
  mediaAccount: string | null;
}

export interface PortalMemberDetail {
  member: PortalMember;
  requests: PortalRequest[];
  following: PortalRequest[];
  removals: PortalRemoval[];

  // The server their account is on; null while they aren't linked.
  mediaServer: string | null;
  history: PortalEvent[];
  historyTrimmedAfter: string | null;
  importedFrom: string | null;
}

export interface PortalQueueItem {
  key: string;
  kind: string;
  since: string;
  title: string | null;
  who: string | null;
  requestId: number | null;
  memberId: number | null;
  whoAvatar: string | null;
  whoHandle: string | null;

  // A removal of a request Sonarr and Radarr don't have (see PortalRemoval).
  recordOnly: boolean;

  // The title, when the item is about one without a request.
  library: PortalLibraryRef | null;
}

export interface PortalInstance {
  id: number;
  name: string;
  contentType: ContentType;
  enabled: boolean;

  // What it's for: requests go by what is asked for, never by member.
  purpose: 'everything' | 'anime' | 'nothing' | 'specialEditions';

  // What a new member gets for the type, read from its instance for everything.
  defaultAccess: AccessState;
}

export interface PortalAccessRequest {
  id: number;
  discordId: string;
  name: string;
  username: string;
  contentTypes: ContentType[];
  note: string | null;
  requested: string;
}

export interface PortalPaused {
  discordId: string;
  name: string;
  since: string;
}

export interface PortalOutageNow {
  instanceId: number;
  instance: string;
  since: string;
  announceOffered: boolean;
  announced: boolean;
  announcedBy: string | null;
}

export interface PortalOutage {
  instance: string;
  started: string;
  ended: string | null;
  announced: string | null;
  announcedBy: string | null;
}

export interface PortalOutages {
  now: PortalOutageNow[];
  history: PortalOutage[];
}

export interface PortalMediaServerProblem {
  id: number;
  contentType: ContentType;
  title: string;
  problem: string;

  // What each side says, and which one the files are.
  says: string | null;
  why: string | null;

  // What the button will do, or the admin can do when there's none.
  plan: string | null;
  button: string | null;

  // What's asked before the button does it.
  question: string | null;

  // The members who asked for it with /repair, and why.
  askedBy: string | null;
  reason: string | null;
  found: string;
  isFixing: boolean;
  isIgnored: boolean;

  // Null for a folder, or a title no app has.
  library: PortalLibraryRef | null;
}

export interface PortalMediaServerProblemDetails {
  row: PortalMediaServerProblem;
  folder: string | null;
  files: string[];
  shownAs: string | null;
  sides: string[];
  app: string | null;
  appUrl: string | null;
  serverUrl: string | null;
  tried: string | null;
}

export interface PortalAuditEntry extends PortalEvent {
  about: string | null;
  requestId: number | null;
  memberId: number | null;
  library?: PortalLibraryRef;
}

export interface PortalSearchResults {
  requests: PortalRequest[];
  members: PortalMember[];
}

// Why a member is suggested for one of the media server's users.
type ServerUserMatch = 'same' | 'close' | 'none';

// Someone the media server is shared with, or who owns it, who isn't linked to a member yet, with the member suggested.
export interface PortalServerUser {
  id: string;
  username: string;
  email: string;
  ownsServer: boolean;

  // What's known of someone with neither name nor email, who can't be linked.
  unnamed: string | null;

  // Whether they may download, as the server says now; left out when it doesn't say.
  downloads?: boolean;
  memberId: number | null;
  match: ServerUserMatch;
}

// A member and their account on the media server. losesLibraries: unlinking ends its share; otherwise it goes back to
// the libraries it had before.
export interface MediaServerLink {
  memberId: number;
  member: string;
  account: string;
  losesLibraries: boolean;

  // The account as the server has it when it owns the server; null for any other.
  owner: { username: string; email: string } | null;

  // Its share, and whether it may download, as the server says now; left out when it doesn't say.
  shareId?: string;
  downloads?: boolean;
}

// One member's link and the accounts it can be changed to, for the window on their page.
export interface MemberLinkChoices {
  // Why the server's accounts couldn't be read.
  error: string | null;
  server: string;
  link: MediaServerLink | null;
  accounts: { id: string; account: string; ownsServer: boolean }[];
}

// The connected media server's unlinked users, the members they can be linked to, and everyone linked.
export interface PortalServerUsers {
  // Why the server's list couldn't be read.
  error?: string;
  server: string;
  ownerKnown: boolean;

  // Whether each person's downloads can be turned on and off, and what to know beside the switches.
  offersDownloads: boolean;
  downloadsNote?: string;
  users: PortalServerUser[];
  members: { id: number; name: string }[];
  linked: MediaServerLink[];
}

// Someone in the Discord server who isn't onboarded yet, for Add member.
export interface PortalServerMember {
  discordId: string;
  name: string;
  username: string;
  avatar: string | null;
  joined: string | null;
  roles: string[];
  importedRequests: number;
}

// What everyone picked gets, per content type; a limit of 0 is none, null the one they had before (removed members).
export interface OnboardAccess {
  contentType: ContentType;
  state: AccessState;
  limit: number | null;
  days: number | null;
}

export type OnboardState = 'waiting' | 'adding' | 'added' | 'failed';

export interface OnboardResult {
  discordId: string;
  name: string;
  state: OnboardState;
  message: string | null;
}

// An onboarding run: each person's part, and whether it's gone through everyone.
export interface OnboardJob {
  id: string;
  people: OnboardResult[];
  isDone: boolean;
}

// Where a title's own page is: the instance it's in and its ID there.
interface PortalLibraryRef {
  instanceId: number;
  itemId: number;
}

// A title in a library that nobody requested. downloaded: its size, null for nothing yet, 0 while that isn't known.
export interface PortalNotRequested extends PortalLibraryRef {
  instance: string;
  contentType: ContentType;
  title: string;
  downloaded: number | null;
  added: string | null;
}

// quality: the one most files have (isMixed: some have another); parts: how many episodes or tracks there are.
export interface PortalDownloaded {
  quality: string | null;
  isMixed: boolean;
  size: number;
  seasons: number[];
  albums: number;
  parts: number;
}

// A library title's own page. requestId: its request, whose page shows it instead; downloaded: null for nothing yet;
// server: the connected media server's name; openRemoval: one that hasn't ended.
export interface PortalLibraryPage extends PortalLibraryRef {
  instance: string;
  contentType: ContentType;
  label: string;
  requestId: number | null;
  downloaded: PortalDownloaded | null;
  server: string | null;
  media: PortalMedia;
  openRemoval?: PortalRemoval;
}

// What the media server shows for a title: as the other title's name, null for an entry without details; or why that can't be said.
export interface PortalServerLook {
  look: {
    state: 'right' | 'someMissing' | 'missing' | 'asAnother' | 'holdsAnothers';
    as: string | null;
    missing: number;
  } | null;
  problem?: string;
}

export interface PortalLibraryTitle extends PortalLibraryRef {
  instance: string;
  // As Sonarr or Radarr has it (what the search matches); label adds the year.
  title: string;
  label: string;
  seasons: number[];
  poster: string | null;
  // An artist: its albums with files by name, and removed only whole here.
  parts: string | null;
  isWholeOnly: boolean;
}

// A changelog line and its group, as Sonarr's System, Updates page groups them.
export interface PortalChange {
  kind: 'new' | 'fixed' | 'changed';
  text: string;
}

export interface PortalVersion {
  version: string;
  date: string | null;
  users: PortalChange[];
  admins: PortalChange[];
  isInstalled: boolean;
}

export interface PortalTitleRemoval {
  title: string;
  removal: PortalRemoval;
  library: PortalLibraryRef | null;
}
