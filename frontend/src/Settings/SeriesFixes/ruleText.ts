import translate from 'Utilities/String/translate';

const SEPARATOR = ' · ';

interface Terms {
  mustContain: string[];
  mustNotContain: string[];
}

// A fix's terms as one short phrase, "Needs: Dual Audio · Not: Dubbed", each part left out when it has no terms.
function ruleText({ mustContain, mustNotContain }: Terms) {
  const parts = [];

  if (mustContain.length) {
    parts.push(translate('SeriesFixNeeds', { terms: mustContain.join(', ') }));
  }

  if (mustNotContain.length) {
    parts.push(translate('SeriesFixNot', { terms: mustNotContain.join(', ') }));
  }

  return parts.join(SEPARATOR);
}

export default ruleText;
