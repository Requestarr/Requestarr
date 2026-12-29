import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import { useLocation } from 'react-router-dom';
import { SelectProvider, useSelect } from 'App/SelectContext';
import AppState from 'App/State/AppState';
import Alert from 'Components/Alert';
import FieldSet from 'Components/FieldSet';
import Icon from 'Components/Icon';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import Popover from 'Components/Tooltip/Popover';
import { icons, kinds, tooltipPositions } from 'Helpers/Props';
import { setImportPreviewTableOption } from 'Store/Actions/importPreviewActions';
import translate from 'Utilities/String/translate';
import getSelectedIds from 'Utilities/Table/getSelectedIds';
import AddServerModal from '../Connections/Discord/AddServerModal';
import { SetupStatus } from '../RequestarrSettingsTypes';
import useRequestarrApi from '../useRequestarrApi';
import useSetupStatus from '../useSetupStatus';
import ImportAccessNotes from './ImportAccessNotes';
import ImportChannels, { Pickable } from './ImportChannels';
import ImportPreview from './ImportPreview';
import ImportRoles from './ImportRoles';
import ImportServers from './ImportServers';
import ImportToolbar from './ImportToolbar';
import {
  ImportAccess,
  ImportChannel,
  ImportJob,
  ImportProgress,
  ImportRole,
  ImportRoleProgress,
} from './importTypes';
import useImportJob from './useImportJob';
import styles from './ImportPage.css';

// Wait this long after the last tick before reading, so ticking several channels or roles reads them in one preview.
const PICK_DELAY_MILLISECONDS = 400;

function Outcome({ job }: { job: ImportJob }) {
  if (job.state === 'failed') {
    return <Alert kind={kinds.DANGER}>{job.problem ?? ''}</Alert>;
  }

  if (!job.result) {
    return null;
  }

  const isDone = job.state === 'imported';

  return (
    <Alert kind={isDone ? kinds.SUCCESS : kinds.INFO}>
      {translate(isDone ? 'ImportDone' : 'ImportChecking', { ...job.result })}
    </Alert>
  );
}

// A list's heading with what it's for behind an info icon, as Sonarr explains its monitoring options.
function Legend({ title, help }: { title: string; help: React.ReactElement }) {
  return (
    <>
      {title}
      <Popover
        anchor={<Icon className={styles.help} name={icons.INFO} />}
        title={translate('ImportFromRequestrr')}
        body={help}
        position={tooltipPositions.RIGHT}
      />
    </>
  );
}

const channelsHelp = (
  <>
    <p>{translate('ImportIntro')}</p>
    <p>{translate('ImportReadInviteHelpText')}</p>
    <p>{translate('ImportPickHelpText')}</p>
  </>
);

// A number for each key, the first time it's seen, kept for good (from 1: the SelectProvider's shift-click range treats
// 0 as none). New keys are numbered while rendering, as React suggests for state that follows a prop.
function useNumbers(keys: string[]) {
  const [numbers, setNumbers] = useState<Record<string, number>>({});
  const unseen = keys.filter((key) => !(key in numbers));

  if (unseen.length) {
    setNumbers((current) =>
      unseen.reduce(
        (next, key) =>
          key in next ? next : { ...next, [key]: Object.keys(next).length + 1 },
        current
      )
    );
  }

  return numbers;
}

// The channels the bot can read, then the roles in its servers, each with a number for the SelectProvider that it keeps:
// a tick stays on its channel or role when the lists load, reload or are narrowed to one server.
function usePickable(readable?: ImportChannel[], roles?: ImportRole[]) {
  const all = useMemo(
    () => [
      ...(readable ?? [])
        .filter((c) => c.canRead)
        .map((c) => ({
          kind: 'channel' as const,
          sourceId: c.id,
          serverId: c.serverId,
          server: c.server ?? '',
          name: c.name ?? c.id,
          hasSourceReplies: !!c.hasSourceReplies,
        })),
      ...(roles ?? []).map((r) => ({
        kind: 'role' as const,
        sourceId: r.id,
        serverId: r.serverId,
        server: r.server ?? '',
        name: r.name ?? r.id,
        hasSourceReplies: false,
      })),
    ],
    [readable, roles]
  );
  const numbers = useNumbers(all.map((p) => `${p.kind}:${p.sourceId}`));

  return useMemo(
    () =>
      all
        .map((p) => ({ ...p, id: numbers[`${p.kind}:${p.sourceId}`] }))
        .filter((p) => p.id !== undefined),
    [all, numbers]
  );
}

// The IDs of the picked items of one kind, sorted, as one key.
function pickedKey(picked: Pickable[], kind: Pickable['kind']) {
  return picked
    .filter((p) => p.kind === kind)
    .map((p) => p.sourceId)
    .sort()
    .join(',');
}

function shownKey(job?: ImportJob) {
  const channels = (job?.channels ?? []).map((c) => c.channelId).sort();
  const roles = (job?.roles ?? []).map((r) => r.roleId).sort();

  return `${channels.join(',')}|${roles.join(',')}`;
}

// The picked channels' and roles' IDs: a new preview a moment after the picks change, or none when nothing is picked.
// Changed: the picks aren't yet what the preview shows, so Import waits rather than write the earlier picks.
function usePickedPreview(items: Pickable[]) {
  const [selectState] = useSelect();
  const importJob = useImportJob();
  const { job, start, reset } = importJob;
  const picked = getSelectedIds(selectState.selectedState)
    .map((id) => items.find((p) => p.id === id))
    .filter((p): p is Pickable => !!p);
  const key = `${pickedKey(picked, 'channel')}|${pickedKey(picked, 'role')}`;

  useEffect(() => {
    const [channels, roles] = key
      .split('|')
      .map((ids) => (ids ? ids.split(',') : []));
    const timer = setTimeout(
      () =>
        channels.length || roles.length ? start(channels, roles) : reset(),
      PICK_DELAY_MILLISECONDS
    );

    return () => clearTimeout(timer);
  }, [key, start, reset]);

  return { ...importJob, isChanged: key !== shownKey(job) };
}

// The channels and roles the current preview is still reading: the only ones that show a spinner. Kept apart, since an
// old server's first channel and its @everyone share the server's ID.
function readingIds(job?: ImportJob) {
  const isReading = job?.state === 'reading';

  return {
    channels: isReading
      ? job.channels.filter((c) => !c.done).map((c) => c.channelId)
      : [],
    roles: isReading
      ? job.roles.filter((r) => !r.done).map((r) => r.roleId)
      : [],
  };
}

// What's been read of each channel or role, kept across previews so one unpicked still shows it.
function useKept<T>(items: T[] | undefined, key: (item: T) => string) {
  const [kept, setKept] = useState<Record<string, T>>({});
  const [seen, setSeen] = useState<T[]>();

  // Each new answer is added while rendering, as React suggests for state that follows a prop.
  if (items !== seen) {
    setSeen(items);
    setKept((current) => ({
      ...current,
      ...Object.fromEntries((items ?? []).map((i) => [key(i), i])),
    }));
  }

  return kept;
}

const channelKey = (c: ImportProgress) => c.channelId;
const roleKey = (r: ImportRoleProgress) => r.roleId;

function useTableOptions() {
  const columns = useSelector((state: AppState) => state.importPreview.columns);
  const dispatch = useDispatch();
  const onTableOptionChange = useCallback(
    (payload: unknown) => dispatch(setImportPreviewTableOption(payload)),
    [dispatch]
  );

  return { columns, onTableOptionChange };
}

interface PickersProps {
  items: Pickable[];
  job?: ImportJob;
  isLoading: boolean;
  isLoadingRoles: boolean;
  isDisabled: boolean;
}

// The channels, then the roles, each with what's been read of it.
function Pickers(props: PickersProps) {
  const { items, job, isLoading, isLoadingRoles, isDisabled } = props;
  const channelProgress = useKept(job?.channels, channelKey);
  const roleProgress = useKept(job?.roles, roleKey);
  const reading = readingIds(job);

  return (
    <>
      <FieldSet
        legend={
          <Legend title={translate('ImportChannels')} help={channelsHelp} />
        }
      >
        <ImportChannels
          channels={items.filter((p) => p.kind === 'channel')}
          isLoading={isLoading}
          progress={channelProgress}
          reading={reading.channels}
          isDisabled={isDisabled}
        />
      </FieldSet>

      <FieldSet
        legend={
          <Legend
            title={translate('ImportRoles')}
            help={<p>{translate('ImportRolesHelpText')}</p>}
          />
        }
      >
        <ImportRoles
          roles={items.filter((p) => p.kind === 'role')}
          isLoading={isLoadingRoles}
          progress={roleProgress}
          reading={reading.roles}
          isDisabled={isDisabled}
        />
      </FieldSet>
    </>
  );
}

// What the preview found, or why it stopped.
function JobResult({ job, error }: { job?: ImportJob; error?: string }) {
  return (
    <>
      {error && <Alert kind={kinds.DANGER}>{error}</Alert>}
      {job && <Outcome job={job} />}
      {job?.warning && <Alert kind={kinds.WARNING}>{job.warning}</Alert>}
      {job?.plan && (
        <ImportPreview
          plan={job.plan}
          hasChannels={job.channels.length > 0}
          hasRoles={job.roles.length > 0}
        />
      )}
    </>
  );
}

interface ImportContentProps {
  access?: ImportAccess;
  setup?: SetupStatus;
  server?: string;
  items: Pickable[];
  isLoading: boolean;
  isLoadingRoles: boolean;
}

// Pick the old Requestrr channels and roles (one server's shown, when its card was pressed; picks elsewhere stay
// picked); the list of what an import would bring in follows the picks, then Import
// in the toolbar writes it (a task in System, then Tasks). Discord is only read; nothing is posted, edited or reacted to
// there.
function ImportContent(props: ImportContentProps) {
  const { access, setup, server, items, isLoading, isLoadingRoles } = props;
  const { job, error, isBusy, isConfirming, isChanged, confirm } =
    usePickedPreview(items);
  const { columns, onTableOptionChange } = useTableOptions();
  const isImporting = job?.state === 'importing' || job?.state === 'checking';
  const [isAdding, setIsAdding] = useState(false);
  const onAdd = useCallback(() => setIsAdding(true), []);
  const onAddClose = useCallback(() => setIsAdding(false), []);

  return (
    <PageContent title={translate('ImportFromRequestrr')}>
      <ImportToolbar
        columns={columns}
        canImport={!isBusy && !isChanged && job?.state === 'ready'}
        isImporting={isImporting}
        onImportPress={confirm}
        onTableOptionChange={onTableOptionChange}
      />

      <PageContentBody>
        <ImportAccessNotes access={access} />

        <ImportServers setup={setup} shown={server} onAdd={onAdd} />

        <Pickers
          items={server ? items.filter((p) => p.serverId === server) : items}
          job={job}
          isLoading={isLoading}
          isLoadingRoles={isLoadingRoles}
          isDisabled={isImporting || isConfirming}
        />

        <JobResult job={job} error={error} />
      </PageContentBody>

      {setup && (
        <AddServerModal
          isOpen={isAdding}
          setup={setup}
          importOnly={true}
          onClose={onAddClose}
        />
      )}
    </PageContent>
  );
}

// The channels and roles follow the bot's servers live: a server it joins for the import shows its channels and roles
// without a refresh.
function ImportPage() {
  const { data: access } = useRequestarrApi<ImportAccess>('import/access');
  const { data: readable, reload } =
    useRequestarrApi<ImportChannel[]>('import/channels');
  const { data: roles, reload: reloadRoles } =
    useRequestarrApi<ImportRole[]>('import/roles');
  const { data: setup } = useSetupStatus();
  const query = new URLSearchParams(useLocation().search);
  const server = query.get('server') ?? undefined;
  const items = usePickable(readable, roles);

  useEffect(reload, [setup, reload]);
  useEffect(reloadRoles, [setup, reloadRoles]);

  return (
    <SelectProvider items={items}>
      <ImportContent
        access={access}
        setup={setup}
        server={server}
        items={items}
        isLoading={!readable}
        isLoadingRoles={!roles}
      />
    </SelectProvider>
  );
}

export default ImportPage;
