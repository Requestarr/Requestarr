import React, { useEffect } from 'react';
import Alert from 'Components/Alert';
import { kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import { MemberLinkChoices } from '../../PortalTypes';
import usePortal from '../../usePortal';
import DownloadsSwitch from '../ServerUsers/DownloadsSwitch';
import useDownloads from '../ServerUsers/useDownloads';

interface MediaAccountDetailProps {
  memberId: number;
  account: string;

  // Counts the page's actions, so the server is asked again after each (another account linked, access changed).
  round: number;
  onDone: () => void;
}

// A member's account on the media server and, once the server has answered, whether it may download.
function MediaAccountDetail(props: MediaAccountDetailProps) {
  const { memberId, account, round, onDone } = props;
  const { data, reload } = usePortal<MemberLinkChoices>(
    `members/${memberId}/media-link`
  );
  const downloads = useDownloads(data, onDone);

  useEffect(() => {
    if (round) {
      reload();
    }
  }, [round, reload]);

  return (
    <>
      {account}
      <DownloadsSwitch
        downloads={downloads}
        shareId={data?.link?.shareId}
        allowed={data?.link?.downloads}
        label={translate('PortalDownloads')}
      />
      {downloads.notice && (
        <Alert kind={kinds.DANGER}>{downloads.notice.message}</Alert>
      )}
    </>
  );
}

export default MediaAccountDetail;
