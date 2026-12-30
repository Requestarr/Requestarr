import React, { useCallback } from 'react';
import CheckInput from 'Components/Form/CheckInput';
import { Downloads } from './useDownloads';
import styles from './ServerUsersTable.css';

interface DownloadsSwitchProps {
  downloads: Downloads;
  shareId?: string;

  // What the server says now; left out when it doesn't say, or nothing is shared with them.
  allowed?: boolean;

  // Beside the switch, where no column heads it.
  label?: string;
}

// Whether one person may download from the media server.
function DownloadsSwitch(props: DownloadsSwitchProps) {
  const { downloads, shareId, allowed, label } = props;
  const { change, isBusy, setAllowed } = downloads;
  const onChange = useCallback(
    ({ value }: { value: boolean }) => {
      if (shareId) {
        setAllowed(shareId, value);
      }
    },
    [shareId, setAllowed]
  );

  if (!shareId || allowed === undefined) {
    return null;
  }

  return (
    <CheckInput
      className={label ? undefined : styles.switch}
      name={`downloads-${shareId}`}
      value={change?.shareId === shareId ? change.allowed : allowed}
      helpText={label}
      isDisabled={isBusy}
      onChange={onChange}
    />
  );
}

export default DownloadsSwitch;
