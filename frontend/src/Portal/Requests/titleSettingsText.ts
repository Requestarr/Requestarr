import translate from 'Utilities/String/translate';
import { AnimeLanguage, PortalLanguage, PortalSeriesFix } from '../PortalTypes';

// A choice in the Edit window: follow what the title would otherwise get, or set it for this title.
export const FOLLOW = 'follow';

export function onOffText(isOn: boolean) {
  return translate(isOn ? 'PortalOn' : 'PortalOff');
}

export function languageText(language: AnimeLanguage) {
  return translate(language === 'sub' ? 'PortalSub' : 'PortalDub');
}

// What the fix asks of a release, in Sonarr's release profile words: what it must contain and must not contain.
function termsText(fix: PortalSeriesFix) {
  return [
    fix.mustContain.length > 0 &&
      translate('PortalSeriesFixRequires', {
        terms: fix.mustContain.join(', '),
      }),
    fix.mustNotContain.length > 0 &&
      translate('PortalSeriesFixKeepsOut', {
        terms: fix.mustNotContain.join(', '),
      }),
  ]
    .filter(Boolean)
    .join('; ');
}

// The fix on the page's Details, read-only: its terms, why, and whether it's used and how that's set.
export function seriesFixText(fix: PortalSeriesFix) {
  const state = translate(
    fix.choice === undefined
      ? 'PortalSeriesFixFollowing'
      : 'PortalSeriesFixChosen',
    { state: onOffText(fix.on) }
  );

  return `${termsText(fix)}: ${fix.reason}. ${state}`;
}

// The show's language on the page's Details: what it has, and whether that's the default or chosen for it.
export function showLanguageText(language: PortalLanguage) {
  return translate(
    language.choice ? 'PortalLanguageChosen' : 'PortalLanguageFollowing',
    { language: languageText(language.current) }
  );
}
