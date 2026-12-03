import React, { useCallback, useEffect } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import AppState from 'App/State/AppState';
import Alert from 'Components/Alert';
import FieldSet from 'Components/FieldSet';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import { inputTypes, kinds } from 'Helpers/Props';
import { fetchOptions } from 'Store/Actions/providerOptionActions';
import { setMediaServerFieldValue } from 'Store/Actions/settingsActions';
import translate from 'Utilities/String/translate';
import { problemOf } from '../MediaManagers/useChoices';
import { MediaServerItem } from './mediaServerSettings';

// The provider action that lists the server's libraries (MediaServerActions on the server), and the field it fills.
const LIBRARIES_ACTION = 'getLibraries';
const LIBRARIES_FIELD = 'libraries';
// A library nobody is shared through Requestarr (its type is empty on the server).
const NOT_SHARED = 'none';

// One of the server's libraries and what it holds (PlexLibrary on the server).
interface Library {
  key: string;
  title: string;
  type: string | null;
}

interface LibraryList {
  items: Library[];
  isFetching: boolean;
  isPopulated: boolean;
  error?: { responseJSON?: { errorMessage?: string }[] | { message?: string } };
}

const setFieldValue = setMediaServerFieldValue as unknown as (change: {
  name: string;
  value: unknown;
}) => { type: string };

function fieldValue(item: MediaServerItem, name: string) {
  return item.fields.find((field) => field.name === name)?.value;
}

function typeChoices() {
  return [
    { key: 'movie', value: translate('MediaServerLibraryMovies') },
    { key: 'tv', value: translate('MediaServerLibraryTv') },
    { key: 'music', value: translate('MediaServerLibraryMusic') },
    { key: NOT_SHARED, value: translate('MediaServerLibraryNotShared') },
  ];
}

// The server's libraries, loaded once it's signed in to and picked, and again when the server or its address changes.
// The field takes the list as it loads, so libraries new on the server are saved with their first guess.
function useLibraries(item: MediaServerItem) {
  const dispatch = useDispatch();
  const list = useSelector(
    (state: AppState) =>
      (state as unknown as { providerOptions: Record<string, LibraryList> })
        .providerOptions[LIBRARIES_ACTION]
  );
  const token = fieldValue(item, 'authToken');
  const serverId = fieldValue(item, 'serverId');
  const url = fieldValue(item, 'url');
  const saved = fieldValue(item, LIBRARIES_FIELD) as Library[] | undefined;

  useEffect(() => {
    if (token && serverId) {
      dispatch(
        fetchOptions({
          section: LIBRARIES_ACTION,
          action: LIBRARIES_ACTION,
          provider: 'mediaserver',
          providerData: item,
        })
      );
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps -- only the sign-in, server and address decide the libraries
  }, [dispatch, token, serverId, url]);

  const loaded = list?.isPopulated && !list.isFetching ? list.items : undefined;

  useEffect(() => {
    const isNew = loaded?.some((l) => !saved?.some((s) => s.key === l.key));

    if (loaded && (isNew || loaded.length !== saved?.length)) {
      dispatch(setFieldValue({ name: LIBRARIES_FIELD, value: loaded }));
    }
  }, [dispatch, loaded, saved]);

  return { list, libraries: saved ?? [] };
}

// What each of the server's libraries holds, as settings rows in Servarr's form groups: movies, TV or music go to the
// members whose access allows them; Not shared goes to nobody. Shown once there's a server to read them from.
function MediaServerLibraries({ item }: { item: MediaServerItem }) {
  const dispatch = useDispatch();
  const { list, libraries } = useLibraries(item);
  const problem = problemOf(list);

  const onChange = useCallback(
    ({ name, value }: { name: string; value: string }) =>
      dispatch(
        setFieldValue({
          name: LIBRARIES_FIELD,
          value: libraries.map((library) =>
            library.key === name
              ? { ...library, type: value === NOT_SHARED ? null : value }
              : library
          ),
        })
      ),
    [dispatch, libraries]
  );

  if (!fieldValue(item, 'serverId')) {
    return null;
  }

  return (
    <FieldSet legend={translate('MediaServerLibraries')}>
      {list?.isFetching && <LoadingIndicator />}
      {problem && <Alert kind={kinds.DANGER}>{problem}</Alert>}

      {libraries.map((library) => (
        <FormGroup key={library.key}>
          <FormLabel>{library.title}</FormLabel>
          <FormInputGroup
            type={inputTypes.SELECT}
            name={library.key}
            value={library.type ?? NOT_SHARED}
            values={typeChoices()}
            helpText={translate('MediaServerLibraryHelpText')}
            onChange={onChange}
          />
        </FormGroup>
      ))}
    </FieldSet>
  );
}

export default MediaServerLibraries;
