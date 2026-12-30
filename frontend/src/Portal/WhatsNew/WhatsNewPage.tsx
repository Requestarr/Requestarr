import React from 'react';
import { useSelector } from 'react-redux';
import FieldSet from 'Components/FieldSet';
import Icon from 'Components/Icon';
import Label from 'Components/Label';
import InlineMarkdown from 'Components/Markdown/InlineMarkdown';
import NotFound from 'Components/NotFound';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import PageSectionContent from 'Components/Page/PageSectionContent';
import { icons, kinds } from 'Helpers/Props';
import createSystemStatusSelector from 'Store/Selectors/createSystemStatusSelector';
import updateStyles from 'System/Updates/UpdateChanges.css';
import updatesStyles from 'System/Updates/Updates.css';
import translate from 'Utilities/String/translate';
import { useDayText } from '../Components/useDateText';
import { PortalChange, PortalVersion } from '../PortalTypes';
import usePortal from '../usePortal';
import styles from '../Portal.css';

// A version's groups, in the order Sonarr's System, Updates page shows New and Fixed.
const KINDS: { kind: PortalChange['kind']; title: string }[] = [
  { kind: 'new', title: 'New' },
  { kind: 'fixed', title: 'Fixed' },
  { kind: 'changed', title: 'Changed' },
];

// The changelog's bold, such as its lines' leads: what's between two pairs of asterisks, kept by the split.
const BOLD = /\*\*(.+?)\*\*/;

function Line({ text }: { text: string }) {
  return (
    <li>
      {text.split(BOLD).map((part, index) =>
        // Every second part was between asterisks.
        // eslint-disable-next-line react/no-array-index-key -- the parts of one line never change
        index % 2 ? <strong key={index}>{part}</strong> : part
      )}
    </li>
  );
}

// One kind's lines under its heading, as Sonarr's update changes are grouped, with its heading style. Servarr's own list
// shows links and code but not bold, so it can't show a bold lead.
function Group({ title, lines }: { title: string; lines: PortalChange[] }) {
  if (!lines.length) {
    return null;
  }

  return (
    <>
      <div className={updateStyles.title}>{title}</div>
      <ul className={styles.changes}>
        {lines.map(({ text }) => (
          <Line key={text} text={text} />
        ))}
      </ul>
    </>
  );
}

function Section({ title, lines }: { title: string; lines: PortalChange[] }) {
  if (!lines.length) {
    return null;
  }

  return (
    <>
      <h4>{title}</h4>
      {KINDS.map(({ kind, title: group }) => (
        <Group
          key={kind}
          title={translate(group)}
          lines={lines.filter((line) => line.kind === kind)}
        />
      ))}
    </>
  );
}

function Versions({ versions }: { versions: PortalVersion[] }) {
  const dayText = useDayText();

  return (
    <>
      {versions.map((version) => (
        <FieldSet
          key={version.version}
          legend={
            <>
              {version.date
                ? `${version.version} · ${dayText(version.date)}`
                : version.version}

              {version.isInstalled ? (
                <Label className={updatesStyles.label} kind={kinds.SUCCESS}>
                  {translate('CurrentlyInstalled')}
                </Label>
              ) : null}
            </>
          }
        >
          <Section title={translate('PortalForUsers')} lines={version.users} />
          <Section
            title={translate('PortalForAdmins')}
            lines={version.admins}
          />
        </FieldSet>
      ))}
    </>
  );
}

function renderVersions(versions: PortalVersion[]) {
  return <Versions versions={versions} />;
}

// Updates by something outside Requestarr: in a container, its image (the image's package_info says so and how). Shown
// the way Sonarr's Updates page shows its external updater: an icon and the message, above the versions.
const BUILT_IN_UPDATERS = ['builtIn', 'script'];

function ExternalUpdater() {
  const { packageUpdateMechanism, packageUpdateMechanismMessage } = useSelector(
    createSystemStatusSelector()
  );

  if (
    !packageUpdateMechanism ||
    BUILT_IN_UPDATERS.includes(packageUpdateMechanism)
  ) {
    return null;
  }

  return (
    <div className={updatesStyles.messageContainer}>
      <Icon name={icons.INFO} size={30} />
      <div className={updatesStyles.message}>
        <InlineMarkdown
          data={packageUpdateMechanismMessage || translate('DockerUpdater')}
        />
      </div>
    </div>
  );
}

// System, Updates: what changed in each version, newest first, those that are out but not installed yet included, as Sonarr's Updates page lists them: the update cards'
// Read changes, both sections, as the admins' updates channel has them, each grouped into New, Fixed and Changed.
function WhatsNewPage() {
  const result = usePortal<PortalVersion[]>('changes');

  return (
    <PageContent title={translate('Updates')}>
      <PageContentBody>
        <ExternalUpdater />
        {result.isNotFound ? (
          <NotFound message={translate('PortalNotFound')} />
        ) : (
          <PageSectionContent
            isFetching={result.isLoading}
            isPopulated={result.data !== undefined}
            error={result.hasError ? result : undefined}
            errorMessage={translate('PortalLoadError')}
          >
            {result.data !== undefined && renderVersions(result.data)}
          </PageSectionContent>
        )}
      </PageContentBody>
    </PageContent>
  );
}

export default WhatsNewPage;
