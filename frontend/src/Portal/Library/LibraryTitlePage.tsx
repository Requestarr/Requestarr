import React, { ReactNode, useCallback, useEffect, useState } from 'react';
import { useSelector } from 'react-redux';
import { Redirect, useParams } from 'react-router-dom';
import AppState from 'App/State/AppState';
import Alert from 'Components/Alert';
import DescriptionList from 'Components/DescriptionList/DescriptionList';
import DescriptionListItem from 'Components/DescriptionList/DescriptionListItem';
import FieldSet from 'Components/FieldSet';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import NotFound from 'Components/NotFound';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import PageToolbar from 'Components/Page/Toolbar/PageToolbar';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import PageToolbarSection from 'Components/Page/Toolbar/PageToolbarSection';
import { icons, kinds } from 'Helpers/Props';
import getPathWithUrlBase from 'Utilities/getPathWithUrlBase';
import translate from 'Utilities/String/translate';
import DetailsHeader, {
  detailsStyles,
} from '../Components/Details/DetailsHeader';
import HeaderLabel from '../Components/Details/HeaderLabel';
import RemovalModal from '../Components/RemovalModal';
import { contentTypeIcon, titleTypeText } from '../portalText';
import { PortalLibraryPage, PortalServerLook } from '../PortalTypes';
import { actionLabel } from '../Requests/ActionButton';
import openInButton from '../Requests/openInButton';
import { releaseText } from '../Requests/RequestMedia';
import RequestPoster from '../Requests/RequestPoster';
import TitleLinksLabel from '../Requests/TitleLinksLabel';
import useMediaServerFix from '../Requests/useMediaServerFix';
import usePortal from '../usePortal';
import usePortalAction from '../usePortalAction';
import { downloadedText, libraryPath, serverLookText } from './libraryText';

// What the media server shows for it, which can take a while to answer.
function ServerLook({ path }: { path: string }) {
  const { data, isLoading } = usePortal<PortalServerLook>(
    `${path}/media-server`
  );

  return (
    <>
      {isLoading
        ? translate('PortalServerChecking')
        : serverLookText(data ?? { look: null })}
    </>
  );
}

// Start removal and Force removal, each asking what it covers first, as a request's page does.
function useLibraryRemoval(
  title: PortalLibraryPage,
  path: string,
  onDone: () => void
) {
  const [asking, setAsking] = useState<'remove' | 'forceRemoval'>();
  const { act, isBusy } = usePortalAction(onDone);
  const onRemovePress = useCallback(() => setAsking('remove'), []);
  const onForcePress = useCallback(() => setAsking('forceRemoval'), []);
  const onClose = useCallback(() => setAsking(undefined), []);
  const onStart = useCallback(
    (seasons: number[], force: boolean) => {
      setAsking(undefined);
      act(`${path}/removal`, { seasons, force });
    },
    [act, path]
  );

  return {
    buttons: [
      <PageToolbarButton
        key="remove"
        label={actionLabel('remove')}
        iconName={icons.DELETE}
        isDisabled={isBusy}
        onPress={onRemovePress}
      />,
      <PageToolbarButton
        key="forceRemoval"
        label={actionLabel('forceRemoval')}
        iconName={icons.DANGER}
        isDisabled={isBusy}
        onPress={onForcePress}
      />,
    ],
    dialog: (
      <RemovalModal
        isOpen={!!asking}
        title={title.label}
        isForce={asking === 'forceRemoval'}
        isRecordOnly={false}
        isWholeOnly={title.contentType === 'music'}
        onStart={onStart}
        onClose={onClose}
      />
    ),
  };
}

interface TitleRowsProps {
  title: PortalLibraryPage;
  path: string;
  round: number;
}

function TitleRows({ title, path, round }: TitleRowsProps) {
  const rows: [string, ReactNode][] = [
    [translate('PortalIn'), title.instance],
    [
      translate('PortalDownloaded'),
      downloadedText(title.contentType, title.downloaded),
    ],
  ];

  // Asked again after each fix (round), and when the files changed.
  if (title.server && title.downloaded) {
    rows.push([
      translate('PortalProblemIn', { server: title.server }),
      <ServerLook key={`${round}-${title.downloaded.size}`} path={path} />,
    ]);
  }

  rows.push([translate('PortalRequestedBy'), translate('PortalNobodyHere')]);

  return (
    <FieldSet legend={translate('Details')}>
      <DescriptionList>
        {rows.map(([name, value]) => (
          <DescriptionListItem key={name} title={name} data={value} />
        ))}
      </DescriptionList>
    </FieldSet>
  );
}

interface LibraryTitleProps {
  title: PortalLibraryPage;
  onDone: () => void;
}

// The page once the title has arrived, laid out as a request's page is.
function LibraryTitle({ title, onDone }: LibraryTitleProps) {
  const { media } = title;
  // The API has the title at its page's address, without the first slash.
  const path = libraryPath(title).slice(1);
  const [round, setRound] = useState(0);
  const onFixed = useCallback(() => setRound((current) => current + 1), []);
  const mediaServerFix = useMediaServerFix(path, onFixed);
  const removal = useLibraryRemoval(title, path, onDone);

  return (
    <>
      <PageToolbar>
        <PageToolbarSection>
          {title.downloaded && mediaServerFix}
          {removal.buttons}
          {openInButton(media)}
        </PageToolbarSection>
      </PageToolbar>

      <PageContentBody innerClassName={detailsStyles.innerContentBody}>
        <DetailsHeader
          backdropUrl={media.poster}
          image={
            <RequestPoster
              className={detailsStyles.posterImage}
              url={media.poster}
              lazy={false}
            />
          }
          title={title.label}
          details={releaseText(media)}
          labels={
            <>
              <HeaderLabel
                iconName={contentTypeIcon(title.contentType)}
                title={translate('PortalType')}
              >
                {titleTypeText(title.contentType)}
              </HeaderLabel>
              {media.page && <TitleLinksLabel page={media.page} />}
            </>
          }
          overview={media.overview}
        />

        <div className={detailsStyles.contentContainer}>
          <TitleRows title={title} path={path} round={round} />
        </div>
      </PageContentBody>

      {removal.dialog}
    </>
  );
}

// A title in a library that nobody requested here: what there is of it, and what an admin can do to it. Once it's
// requested, its page is the request's.
function LibraryTitlePage() {
  const { instanceId, itemId } = useParams<{
    instanceId: string;
    itemId: string;
  }>();
  const { data, isLoading, isNotFound, hasError, reload } =
    usePortal<PortalLibraryPage>(`library/${instanceId}/${itemId}`);
  const changed = useSelector((state: AppState) => state.app.portalChanged);

  useEffect(() => {
    if (changed) {
      reload();
    }
  }, [changed, reload]);

  if (data?.requestId) {
    return <Redirect to={getPathWithUrlBase(`/requests/${data.requestId}`)} />;
  }

  return (
    <PageContent title={data?.label ?? translate('PortalTitle')}>
      {data ? (
        <LibraryTitle title={data} onDone={reload} />
      ) : (
        <PageContentBody>
          {isNotFound && (
            <NotFound message={translate('PortalLibraryTitleGone')} />
          )}
          {isLoading && <LoadingIndicator />}
          {hasError && (
            <Alert kind={kinds.DANGER}>{translate('PortalLoadError')}</Alert>
          )}
        </PageContentBody>
      )}
    </PageContent>
  );
}

export default LibraryTitlePage;
