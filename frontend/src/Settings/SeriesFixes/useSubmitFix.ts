import { useCallback, useEffect, useState } from 'react';
import { callRequestarrApi } from 'Settings/Requestarr/requestarrApi';
import {
  SeriesFixIssue,
  SeriesFixSubmission,
  SeriesFixTerms,
  SeriesFixTitle,
} from './seriesFixTypes';

const EMPTY: SeriesFixSubmission = {
  connectionId: 0,
  externalId: 0,
  name: '',
  description: '',
  why: '',
  mustContain: [],
  mustNotContain: [],
};

interface Library {
  connectionId: number;
  titles: SeriesFixTitle[];
  error?: string;
}

// The chosen connection's library, for the title list; none until a connection is chosen, or while it loads.
export function useLibrary(connectionId: number) {
  const [library, setLibrary] = useState<Library>({
    connectionId: 0,
    titles: [],
  });

  useEffect(() => {
    if (connectionId) {
      callRequestarrApi<SeriesFixTitle[]>(
        `seriesfixes/library/${connectionId}`
      ).then(
        (titles) => setLibrary({ connectionId, titles }),
        (failure: Error) =>
          setLibrary({ connectionId, titles: [], error: failure.message })
      );
    }
  }, [connectionId]);

  return library.connectionId === connectionId
    ? library
    : { connectionId, titles: [] };
}

// The form: a change of connection clears the title and its terms, and a chosen title's terms are read from its app.
export function useSubmission() {
  const [form, setForm] = useState(EMPTY);
  const { connectionId } = form;

  const onChange = useCallback(
    ({ name, value }: { name: string; value: unknown }) => {
      setForm((current) => ({
        ...current,
        [name]: value,
        ...(name === 'connectionId' && {
          externalId: 0,
          mustContain: [],
          mustNotContain: [],
        }),
      }));

      if (name === 'externalId' && value) {
        callRequestarrApi<SeriesFixTerms>(
          `seriesfixes/prefill/${connectionId}/${value}`
        ).then((terms) => setForm((latest) => ({ ...latest, ...terms })));
      }
    },
    [connectionId]
  );

  return { form, onChange };
}

// Preview, then Submit: the issue exactly as it will be filed, or why it can't be; after Submit, the answer.
export function useFiling(form: SeriesFixSubmission) {
  const [issue, setIssue] = useState<SeriesFixIssue>();
  const [problem, setProblem] = useState<string>();
  const [filed, setFiled] = useState<string>();
  const [isBusy, setIsBusy] = useState(false);

  const send = useCallback(
    <T>(path: string, done: (answer: T) => void) => {
      setIsBusy(true);
      setProblem(undefined);
      callRequestarrApi<T>(path, 'POST', form)
        .then(done, (failure: Error) => setProblem(failure.message))
        .finally(() => setIsBusy(false));
    },
    [form]
  );

  const onPreview = useCallback(
    () => send<SeriesFixIssue>('seriesfixes/preview', setIssue),
    [send]
  );
  const onSubmit = useCallback(
    () =>
      send<{ message: string }>('seriesfixes/submit', (answer) =>
        setFiled(answer.message)
      ),
    [send]
  );
  const onBack = useCallback(() => setIssue(undefined), []);

  return { issue, problem, filed, isBusy, onPreview, onSubmit, onBack };
}
