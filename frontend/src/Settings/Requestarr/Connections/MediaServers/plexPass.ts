import { useEffect } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import AppState from 'App/State/AppState';
import { fetchOptions } from 'Store/Actions/providerOptionActions';
import { setMediaServerFieldValue } from 'Store/Actions/settingsActions';
import { ProviderField } from 'typings/MediaManager';
import translate from 'Utilities/String/translate';
import { fieldValue, ProviderItem } from '../Providers/providerConnection';

// The provider action that asks Plex whether the signed-in account has Plex Pass (MediaServerActions on the server), and
// the hidden field that keeps the answer.
const PLEX_PASS_ACTION = 'getPlexPass';
const PLEX_PASS_FIELD = 'plexPass';
const EDITIONS_FIELD = 'editions';
const GET_PLEX_PASS = 'https://plex.tv/plex-pass';

interface PlexPassAnswer {
  items: { hasPlexPass: boolean }[];
  isFetching: boolean;
  isPopulated: boolean;
}

const setFieldValue = setMediaServerFieldValue as unknown as (change: {
  name: string;
  value: unknown;
}) => { type: string };

// Asked when the form opens and after each sign-in, so an account that got (or gave up) Plex Pass is noticed.
export function usePlexPass(item: ProviderItem) {
  const dispatch = useDispatch();
  const answer = useSelector(
    (state: AppState) =>
      (state as unknown as { providerOptions: Record<string, PlexPassAnswer> })
        .providerOptions[PLEX_PASS_ACTION]
  );
  const token = fieldValue(item, 'authToken');
  const known = !!fieldValue(item, PLEX_PASS_FIELD);
  const hasPlexPass =
    answer?.isPopulated && !answer.isFetching
      ? answer.items[0]?.hasPlexPass
      : undefined;

  useEffect(() => {
    if (token) {
      dispatch(
        fetchOptions({
          section: PLEX_PASS_ACTION,
          action: PLEX_PASS_ACTION,
          provider: 'mediaserver',
          providerData: item,
        })
      );
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps -- only the account signed in decides it
  }, [dispatch, token]);

  useEffect(() => {
    if (hasPlexPass !== undefined && hasPlexPass !== known) {
      dispatch(setFieldValue({ name: PLEX_PASS_FIELD, value: hasPlexPass }));
    }
  }, [dispatch, hasPlexPass, known]);
}

// Plex lists editions only for an account with Plex Pass: without it the toggle can't be turned on, and says where to get
// it. One left on when Plex Pass ended can still be turned off.
export function editionsProps(field: ProviderField, item: ProviderItem) {
  if (field.name !== EDITIONS_FIELD || fieldValue(item, PLEX_PASS_FIELD)) {
    return {};
  }

  return {
    isDisabled: !field.value,
    ...(fieldValue(item, 'authToken')
      ? { helpLink: GET_PLEX_PASS, helpLinkText: translate('GetPlexPass') }
      : {}),
  };
}
