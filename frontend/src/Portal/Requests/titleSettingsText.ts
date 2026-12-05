import ruleText from 'Settings/SeriesFixes/ruleText';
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

// A title's fix in one line: its terms, and whether it's applied, as "Not: Horizons (On)".
export function seriesFixText(fix: PortalSeriesFix) {
  return translate('PortalSeriesFixValue', {
    rule: ruleText(fix),
    state: onOffText(fix.on),
  });
}
