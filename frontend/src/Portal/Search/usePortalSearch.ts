import { useEffect, useRef, useState } from 'react';
import { useSelector } from 'react-redux';
import AppState from 'App/State/AppState';
import { callApi } from 'Settings/Requestarr/requestarrApi';
import translate from 'Utilities/String/translate';
import { libraryPath } from '../Library/libraryText';
import { titleText } from '../portalText';
import {
  PortalLibraryTitle,
  PortalPerson,
  PortalSearchResults,
} from '../PortalTypes';

// Typing pauses this long before the portal is asked, so each key doesn't send a search.
const TYPING_PAUSE_MS = 250;

// path: the page it opens. poster: a title's (null while it has none); detail: where a library title is.
export interface SearchItem {
  group: string;
  label: string;
  path: string;
  poster?: string | null;
  detail?: string;
  person?: { avatar: string | null; handle: string | null };
  requester?: PortalPerson;
}

// The header search's results as one list: requests, members, then library titles nobody requested here, which come
// last since their answer is slower and must not move what's highlighted above them.
export function searchItems(
  results?: PortalSearchResults,
  library: PortalLibraryTitle[] = []
): SearchItem[] {
  const requests = (results?.requests ?? []).map((request) => ({
    group: translate('PortalRequests'),
    label: titleText(request),
    path: `/requests/${request.id}`,
    poster: request.media?.poster ?? null,
    requester: request.requester ?? undefined,
  }));

  const titles = library.map((title) => ({
    group: translate('PortalInLibraryNotRequested'),
    label: title.label,
    path: libraryPath(title),
    poster: title.poster,
    detail: title.instance,
  }));

  const members = (results?.members ?? []).map((member) => ({
    group: translate('PortalMembers'),
    label: member.name,
    path: `/members/${member.id}`,
    person: { avatar: member.avatar, handle: member.discordName },
  }));

  return [...requests, ...members, ...titles];
}

interface Answer<T> {
  key: string;
  ask: number;
  found?: T;
}

// The portal's answer at /portal/{path}?term= for the words typed, once typing pauses. opened: when the list was opened,
// 0 while it's closed. Asked again each time it opens, and while it's open whenever what it shows changed: an answer
// from an earlier opening is never shown, and a slow one never replaces a later one.
function useAnswer<T>(path: string, wanted: string, opened: number) {
  const [answer, setAnswer] = useState<Answer<T>>();
  const changed = useSelector((state: AppState) => state.app.portalChanged);
  const asks = useRef(0);
  const key = `${opened}:${wanted}`;

  useEffect(() => {
    if (!wanted || !opened) {
      return undefined;
    }

    const pause = setTimeout(() => {
      const ask = ++asks.current;
      const settle = (found?: T) =>
        setAnswer((current) =>
          current && current.ask > ask ? current : { key, ask, found }
        );

      callApi<T>(`/portal/${path}?term=${encodeURIComponent(wanted)}`).then(
        settle,
        () => settle()
      );
    }, TYPING_PAUSE_MS);

    return () => clearTimeout(pause);
  }, [path, wanted, opened, key, changed]);

  return answer?.key === key ? answer.found : undefined;
}

// What Requestarr has for the words typed in the header: requests by title, members by name or Discord username, and
// (asked separately, since it reads every connected app) library titles. Nothing while the box is empty.
function usePortalSearch(term: string, opened: number) {
  const wanted = term.trim();

  return {
    results: useAnswer<PortalSearchResults>('search', wanted, opened),
    library: useAnswer<PortalLibraryTitle[]>('library', wanted, opened),
  };
}

export default usePortalSearch;
