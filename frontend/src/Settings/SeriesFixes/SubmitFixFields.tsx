import React from 'react';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import { inputTypes } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import {
  SeriesFixConnection,
  SeriesFixSubmission,
  SeriesFixTitle,
} from './seriesFixTypes';

type OnChange = (change: { name: string; value: unknown }) => void;

interface FieldProps {
  name: keyof SeriesFixSubmission;
  label: string;
  help: string;
  type: string;
  form: SeriesFixSubmission;
  onChange: OnChange;
  values?: { key: number; value: string }[];
  errors?: { message: string }[];
}

// One field with its label and one line of help.
function Field({
  name,
  label,
  help,
  type,
  form,
  onChange,
  values,
  errors,
}: FieldProps) {
  return (
    <FormGroup>
      <FormLabel>{translate(label)}</FormLabel>
      <FormInputGroup
        type={type}
        name={name}
        value={form[name]}
        values={values}
        errors={errors}
        helpText={translate(help)}
        onChange={onChange}
      />
    </FormGroup>
  );
}

interface SubmitFixFieldsProps {
  form: SeriesFixSubmission;
  connections: SeriesFixConnection[];
  titles: SeriesFixTitle[];
  libraryError?: string;
  onChange: OnChange;
}

// The title from a connected Sonarr's or Radarr's library, its terms (read from its app, then the admin's to change),
// and the fix's name, description and why.
function SubmitFixFields({
  form,
  connections,
  titles,
  libraryError,
  onChange,
}: SubmitFixFieldsProps) {
  const pick = { key: 0, value: translate('SubmitFixChoose') };
  const props = { form, onChange };

  return (
    <>
      <Field
        {...props}
        name="connectionId"
        label="SubmitFixConnection"
        help="SubmitFixConnectionHelpText"
        type={inputTypes.SELECT}
        values={[
          pick,
          ...connections.map((c) => ({ key: c.id, value: c.name })),
        ]}
      />
      <Field
        {...props}
        name="externalId"
        label="SubmitFixTitle"
        help="SubmitFixTitleHelpText"
        type={inputTypes.SELECT}
        values={[
          pick,
          ...titles.map((t) => ({ key: t.externalId, value: t.title })),
        ]}
        errors={libraryError ? [{ message: libraryError }] : []}
      />
      <Field
        {...props}
        name="mustContain"
        label="SeriesFixMustContain"
        help="SubmitFixTermsHelpText"
        type={inputTypes.TEXT_TAG}
      />
      <Field
        {...props}
        name="mustNotContain"
        label="SeriesFixMustNotContain"
        help="SubmitFixTermsHelpText"
        type={inputTypes.TEXT_TAG}
      />
      <Field
        {...props}
        name="name"
        label="SeriesFixName"
        help="SubmitFixNameHelpText"
        type={inputTypes.TEXT}
      />
      <Field
        {...props}
        name="description"
        label="SeriesFixDescription"
        help="SubmitFixDescriptionHelpText"
        type={inputTypes.TEXT}
      />
      <Field
        {...props}
        name="why"
        label="SubmitFixWhy"
        help="SubmitFixWhyHelpText"
        type={inputTypes.TEXT_AREA}
      />
    </>
  );
}

export default SubmitFixFields;
