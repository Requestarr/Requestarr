import React from 'react';
import FieldSet from 'Components/FieldSet';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import { inputTypes } from 'Helpers/Props';
import { InputChanged } from 'typings/inputs';
import { Pending } from 'typings/pending';
import translate from 'Utilities/String/translate';

interface SeriesFixesSettingsProps {
  settings: { autoApplySeriesFixes: Pending<boolean> };
  onInputChange: (change: InputChanged) => void;
}

// The fixes that come with Requestarr, on or off for the whole server, as Sonarr's General settings group a feature's
// switches in a section of their own. A title's own page overrides it.
function SeriesFixesSettings({
  settings,
  onInputChange,
}: SeriesFixesSettingsProps) {
  return (
    <FieldSet legend={translate('SeriesFixes')}>
      <FormGroup>
        <FormLabel>{translate('AutoApplySeriesFixes')}</FormLabel>

        <FormInputGroup
          type={inputTypes.CHECK}
          name="autoApplySeriesFixes"
          helpText={translate('AutoApplySeriesFixesHelpText')}
          onChange={onInputChange}
          {...settings.autoApplySeriesFixes}
        />
      </FormGroup>
    </FieldSet>
  );
}

export default SeriesFixesSettings;
