import React from 'react';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import { inputTypes } from 'Helpers/Props';
import { InputChanged } from 'typings/inputs';
import { Pending } from 'typings/pending';
import translate from 'Utilities/String/translate';

interface GlobalSeriesFixSettingProps {
  setting: Pending<boolean>;
  onInputChange: (change: InputChanged) => void;
}

// The global default every Sonarr and Radarr connection starts from (their Apply series fixes is Global Default until
// changed), at the top of Series Fixes, as Sonarr puts a page's own switches above its list.
function GlobalSeriesFixSetting({
  setting,
  onInputChange,
}: GlobalSeriesFixSettingProps) {
  return (
    <FormGroup>
      <FormLabel>{translate('AutoApplySeriesFixes')}</FormLabel>

      <FormInputGroup
        type={inputTypes.CHECK}
        name="autoApplySeriesFixes"
        helpText={translate('AutoApplySeriesFixesHelpText')}
        onChange={onInputChange}
        {...setting}
      />
    </FormGroup>
  );
}

export default GlobalSeriesFixSetting;
