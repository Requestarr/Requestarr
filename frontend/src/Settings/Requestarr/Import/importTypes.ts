// What /api/v1/requestarr/import/... answers (src/NzbDrone.Core/Requestarr/Imports). Discord IDs are text: they're
// too long for a browser's numbers. Empty values are left out.
export interface ImportAccess {
  messageContent?: boolean;
  portalUrl?: string;
}

export interface ImportChannel {
  id: string;
  server?: string;
  serverId?: string;
  name?: string;
  canRead: boolean;
  problem?: string;

  // Requestrr answered there, going by the channel's newest messages.
  hasSourceReplies?: boolean;
}

export interface ImportRole {
  id: string;
  server?: string;
  serverId?: string;
  name?: string;
  canRead: boolean;
  problem?: string;
}

interface ImportPerson {
  discordId: string;
  name: string;
  userId?: number;
}

interface ImportFollower {
  person: ImportPerson;
  asked: string;
}

export interface PlannedRequest {
  type: 'movie' | 'tv';
  title: string;
  year?: number;
  instance?: string;
  requester: ImportPerson;
  requested: string;
  seasons: number[];
  available?: string;
  hasFiles: boolean;
  outcome: 'sent' | 'alreadyAvailable';
  inLibrary: boolean;
  followers: ImportFollower[];
}

export interface PlannedFollow {
  requestId: number;
  type: 'movie' | 'tv';
  title: string;
  year?: number;
  requester?: string;
  requested: string;
  instance?: string;
  followers: ImportFollower[];
}

interface PlannedLink {
  requestId: number;
  title: string;
  instance: string;
}

// Someone holding a chosen role who isn't a requester or follower above; source: the role and its server.
interface RolePerson {
  person: ImportPerson;
  source: string;
}

export interface ImportPlan {
  requests: PlannedRequest[];
  people: RolePerson[];
  follows: PlannedFollow[];
  links: PlannedLink[];
  notRequests: number;
  noRequester: number;
  messagesRead: number;
  alreadyImported: number;
}

export interface ImportProgress {
  channelId: string;
  name?: string;
  read: number;
  done: boolean;
}

export interface ImportRoleProgress {
  roleId: string;
  members: number;
  done: boolean;
}

export interface ImportJob {
  id: string;
  // checking: written, while what each title has downloaded is looked up.
  state: 'reading' | 'ready' | 'importing' | 'checking' | 'failed' | 'imported';
  channels: ImportProgress[];
  roles: ImportRoleProgress[];
  problem?: string;
  warning?: string;
  plan?: ImportPlan;
  result?: {
    requests: number;
    notInLibrary: number;
    followers: number;
    people: number;
    linked: number;
  };
}
