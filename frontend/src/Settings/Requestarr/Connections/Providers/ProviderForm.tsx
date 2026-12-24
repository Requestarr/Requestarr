import React, { ComponentType, useCallback } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import AppState from 'App/State/AppState';
import Form from 'Components/Form/Form';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import ProviderFieldFormGroup from 'Components/Form/ProviderFieldFormGroup';
import { inputTypes } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import { ProviderConnection, ProviderSettings } from './providerConnection';

interface SettingChange {
  name: string;
  value: unknown;
}

// Servarr's provider field, typed loosely: it hands any other prop to its input.
const ProviderFieldGroup = ProviderFieldFormGroup as unknown as ComponentType<
  Record<string, unknown>
>;

interface ProviderFormProps {
  connection: ProviderConnection;
  settings: ProviderSettings;
}

// A provider's settings, as Prowlarr's application modal shows them: its name, then its fields from the schema (for
// Plex: Sign in with Plex, the server, its address under Show Advanced), then what's its own.
function ProviderForm({ connection, settings }: ProviderFormProps) {
  const dispatch = useDispatch();
  const advancedSettings = useSelector(
    (state: AppState) => state.settings.advancedSettings
  );
  const {
    provider,
    section,
    actions,
    isSingle,
    fieldLabel,
    fieldProps,
    Extra,
  } = connection;
  const { item, validationErrors, validationWarnings } = settings;

  const onInputChange = useCallback(
    (change: SettingChange) => dispatch(actions.setValue(change)),
    [dispatch, actions]
  );
  const onFieldChange = useCallback(
    (change: SettingChange) => dispatch(actions.setFieldValue(change)),
    [dispatch, actions]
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
          helpText={isSingle ? undefined : translate('BackendNameHelpText')}
          {...item.name}
          onChange={onInputChange}
        />
      </FormGroup>

      {item.fields.map((field) => (
        <ProviderFieldGroup
          key={field.name}
          advancedSettings={advancedSettings}
          provider={provider}
          providerData={item}
          section={section}
          {...field}
          label={fieldLabel?.(field) ?? field.label}
          {...fieldProps?.(field, item)}
          onChange={onFieldChange}
        />
      ))}

      {Extra && <Extra item={item} />}
    </Form>
  );
}

export default ProviderForm;
