import React, { ComponentType, useCallback } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import AppState from 'App/State/AppState';
import Form from 'Components/Form/Form';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import ProviderFieldFormGroup from 'Components/Form/ProviderFieldFormGroup';
import { inputTypes } from 'Helpers/Props';
import {
  setMediaServerFieldValue,
  setMediaServerValue,
} from 'Store/Actions/settingsActions';
import translate from 'Utilities/String/translate';
import MediaServerLibraries from './MediaServerLibraries';
import {
  MEDIA_SERVERS_SECTION,
  MediaServerSettings,
} from './mediaServerSettings';

interface SettingChange {
  name: string;
  value: unknown;
}

// Servarr's provider field, typed loosely: it hands any other prop to its input.
const ProviderFieldGroup = ProviderFieldFormGroup as unknown as ComponentType<
  Record<string, unknown>
>;

// Servarr's value actions, typed: their payload creators are JavaScript.
const setValue = setMediaServerValue as unknown as (change: SettingChange) => {
  type: string;
};
const setFieldValue = setMediaServerFieldValue as unknown as (
  change: SettingChange
) => { type: string };

// A media server's settings, as Prowlarr's application modal shows them: its name, then its provider fields from the
// schema (for Plex: Sign in with Plex, the server, its address under Show Advanced), then what each library holds.
function MediaServerForm({ settings }: { settings: MediaServerSettings }) {
  const dispatch = useDispatch();
  const advancedSettings = useSelector(
    (state: AppState) => state.settings.advancedSettings
  );
  const { item, validationErrors, validationWarnings } = settings;

  const onInputChange = useCallback(
    (change: SettingChange) => dispatch(setValue(change)),
    [dispatch]
  );
  const onFieldChange = useCallback(
    (change: SettingChange) => dispatch(setFieldValue(change)),
    [dispatch]
  );

  return (
    <Form
      validationErrors={validationErrors}
      validationWarnings={validationWarnings}
    >
      <FormGroup>
        <FormLabel>{translate('BackendName')}</FormLabel>
        <FormInputGroup
          type={inputTypes.TEXT}
          name="name"
          helpText={translate('BackendNameHelpText')}
          {...item.name}
          onChange={onInputChange}
        />
      </FormGroup>

      {item.fields.map((field) => (
        <ProviderFieldGroup
          key={field.name}
          advancedSettings={advancedSettings}
          provider="mediaserver"
          providerData={item}
          section={MEDIA_SERVERS_SECTION}
          {...field}
          onChange={onFieldChange}
        />
      ))}

      <MediaServerLibraries item={item} />
    </Form>
  );
}

export default MediaServerForm;
