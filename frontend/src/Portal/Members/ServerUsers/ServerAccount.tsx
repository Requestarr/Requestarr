import React, { ReactNode } from 'react';
import Label from 'Components/Label';
import { kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import styles from './ServerUsersTable.css';

interface ServerAccountProps {
  username: string;
  email: string;
  ownsServer: boolean;

  // More tags beside the owner's.
  children?: ReactNode;
}

// An account on the media server: its name and email, and its tags.
function ServerAccount(props: ServerAccountProps) {
  const { username, email, ownsServer, children } = props;

  return (
    <>
      {username || email}
      {username && email ? <div>{email}</div> : null}
      {(ownsServer || children) && (
        <div className={styles.tag}>
          {ownsServer && (
            <Label kind={kinds.INFO}>{translate('PortalOwnsServer')}</Label>
          )}
          {children}
        </div>
      )}
    </>
  );
}

export default ServerAccount;
