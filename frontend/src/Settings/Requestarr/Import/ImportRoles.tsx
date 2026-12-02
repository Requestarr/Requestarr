import React from 'react';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import translate from 'Utilities/String/translate';
import { byServer, Pickable, PickRow } from './ImportChannels';
import { ImportRoleProgress } from './importTypes';
import styles from './ImportChannels.css';

interface ImportRolesProps {
  roles: Pickable[];
  progress: Record<string, ImportRoleProgress>;

  // The roles the preview is still reading.
  reading: string[];
  isLoading: boolean;
  isDisabled: boolean;
}

// The roles in the bot's servers, picked like the channels: ticking one brings in everyone holding it, with or without
// requests, and shows how many people that is.
function ImportRoles(props: ImportRolesProps) {
  const { roles, progress, reading, isLoading, isDisabled } = props;
  const row = (role: Pickable) => {
    const roleProgress = progress[role.sourceId];

    return (
      <PickRow
        key={role.sourceId}
        item={role}
        label={`@${role.name}`}
        note={
          roleProgress?.done
            ? translate('ImportRoleMembers', {
                count: roleProgress.members.toLocaleString(),
              })
            : undefined
        }
        isReading={reading.includes(role.sourceId)}
        isDisabled={isDisabled}
      />
    );
  };

  if (isLoading) {
    return <LoadingIndicator />;
  }

  return roles.length ? (
    <>{byServer(roles, row)}</>
  ) : (
    <div className={styles.none}>{translate('ImportNoRoles')}</div>
  );
}

export default ImportRoles;
