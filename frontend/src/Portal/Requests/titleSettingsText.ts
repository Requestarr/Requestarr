import translate from 'Utilities/String/translate';
import { AnimeLanguage, PortalSeriesFix } from '../PortalTypes';

// A choice in the Edit window: what the title gets from its connection, or set for this title.
export const FOLLOW = 'follow';

export function onOffText(isOn: boolean) {
  return translate(isOn ? 'PortalOn' : 'PortalOff');
}

export function languageText(language: AnimeLanguage) {
  return translate(language === 'sub' ? 'PortalSub' : 'PortalDub');
}

// The first choice of a title's dropdown: its connection's value, as Sonarr names a choice that takes another's.
export function connectionDefaultText(value: string) {
  return translate('PortalConnectionDefault', { value });
}

// The fix's name and description, from the list.
export function seriesFixText(fix: PortalSeriesFix) {
  return translate('PortalSeriesFixText', {
    name: fix.name,
    description: fix.description,
  });
}
