import { groupBy } from 'lodash';
import React, { ReactNode, useCallback, useState } from 'react';
import { useSelect } from 'App/SelectContext';
import CheckInput from 'Components/Form/CheckInput';
import Icon from 'Components/Icon';
import Link from 'Components/Link/Link';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import { icons } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import { ImportProgress } from './importTypes';
import styles from './ImportChannels.css';

// A channel the bot can read, or a role in one of its servers, numbered for the page's SelectProvider (Discord's IDs
// are too long for its numbers).
export interface Pickable {
  id: number;
  kind: 'channel' | 'role';
  sourceId: string;
  serverId?: string;
  server: string;
  name: string;
  hasSourceReplies: boolean;
}

interface PickRowProps {
  item: Pickable;
  label: string;

  // What's been read of it, once it has been.
  note?: string;
  isReading: boolean;
  isDisabled: boolean;
}

interface CheckChange {
  value: boolean;
  shiftKey?: boolean;
}

// A channel's or role's box and name, with what's been read of it.
export function PickRow({
  item,
  label,
  note,
  isReading,
  isDisabled,
}: PickRowProps) {
  const [selectState, selectDispatch] = useSelect();
  const onChange = useCallback(
    ({ value, shiftKey = false }: CheckChange) =>
      selectDispatch({
        type: 'toggleSelected',
        id: item.id,
        isSelected: value,
        shiftKey,
      }),
    [item.id, selectDispatch]
  );

  return (
    <div className={styles.channel}>
      <CheckInput
        containerClassName={styles.check}
        name={item.sourceId}
        value={!!selectState.selectedState[item.id]}
        isDisabled={isDisabled}
        onChange={onChange}
      />
      <span className={styles.name}>{label}</span>
      {note && <span className={styles.read}>{note}</span>}
      {isReading && (
        <Icon className={styles.read} name={icons.SPINNER} isSpinning={true} />
      )}
    </div>
  );
}

// Each server's name over its items' rows, in as many narrow columns as fit.
export function byServer(
  items: Pickable[],
  row: (item: Pickable) => ReactNode
) {
  return Object.entries(groupBy(items, (i) => i.server)).map(
    ([server, inServer]) => (
      <div key={server} className={styles.server}>
        <div className={styles.serverName}>{server}</div>
        <div className={styles.columns}>{inServer.map(row)}</div>
      </div>
    )
  );
}

interface ImportChannelsProps {
  channels: Pickable[];
  progress: Record<string, ImportProgress>;

  // The channels the preview is still reading.
  reading: string[];
  isLoading: boolean;
  isDisabled: boolean;
}

// The channels Requestrr answered in (and any already ticked), or on request every channel the bot can read, under
// their server's name. Ticking one reads it (once; Requestarr keeps what it read).
function ImportChannels(props: ImportChannelsProps) {
  const { channels, progress, reading, isLoading, isDisabled } = props;
  const [selectState] = useSelect();
  const [showAll, setShowAll] = useState(false);
  const onTogglePress = useCallback(() => setShowAll((all) => !all), []);
  const shown = showAll
    ? channels
    : channels.filter(
        (c) => c.hasSourceReplies || selectState.selectedState[c.id]
      );
  const row = (channel: Pickable) => {
    const read = progress[channel.sourceId]?.read;

    return (
      <PickRow
        key={channel.sourceId}
        item={channel}
        label={`#${channel.name}`}
        note={
          read === undefined
            ? undefined
            : translate('ImportMessagesRead', { count: read.toLocaleString() })
        }
        isReading={reading.includes(channel.sourceId)}
        isDisabled={isDisabled}
      />
    );
  };

  if (isLoading) {
    return <LoadingIndicator />;
  }

  return (
    <>
      {!shown.length && (
        <div className={styles.none}>
          {translate(
            channels.length
              ? 'ImportNoRequestrrChannels'
              : 'ImportNoReadableChannels'
          )}
        </div>
      )}

      {byServer(shown, row)}

      {channels.length > 0 && (
        <Link className={styles.toggle} onPress={onTogglePress}>
          {showAll
            ? translate('ImportShowRequestrrChannels')
            : translate('ImportShowAllChannels', { count: channels.length })}
        </Link>
      )}
    </>
  );
}

export default ImportChannels;
