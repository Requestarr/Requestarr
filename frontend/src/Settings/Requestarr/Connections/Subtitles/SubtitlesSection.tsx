import React from 'react';
import Icon from 'Components/Icon';
import Popover from 'Components/Tooltip/Popover';
import { icons, tooltipPositions } from 'Helpers/Props';
import {
  cancelSaveSubtitleApp,
  cancelTestSubtitleApp,
  deleteSubtitleApp,
  fetchSubtitleApps,
  fetchSubtitleAppSchema,
  saveSubtitleApp,
  selectSubtitleAppSchema,
  setSubtitleAppFieldValue,
  setSubtitleAppValue,
  testSubtitleApp,
} from 'Store/Actions/settingsActions';
import { ProviderField } from 'typings/MediaManager';
import translate from 'Utilities/String/translate';
import { ProviderConnection } from '../Providers/providerConnection';
import ProviderSection from '../Providers/ProviderSection';
import styles from './SubtitlesSection.css';

const TYPE_FIELD = 'defaultType';

function TypesHelp() {
  return (
    <>
      <div>{translate('SubtitlesTypeFull')}</div>
      <div>{translate('SubtitlesTypeSdh')}</div>
      <div>{translate('SubtitlesTypeForced')}</div>
    </>
  );
}

// The type's label has what each type holds behind an info icon, as Sonarr explains its monitoring options.
function fieldLabel({ name, label }: ProviderField) {
  if (name !== TYPE_FIELD) {
    return label;
  }

  return (
    <>
      {label}
      <Popover
        anchor={<Icon className={styles.help} name={icons.INFO} />}
        title={label}
        body={<TypesHelp />}
        position={tooltipPositions.RIGHT}
      />
    </>
  );
}

// The app /subtitles asks (Bazarr), one at a time. The actions are Servarr's, in JavaScript.
const subtitleApps: ProviderConnection = {
  stateKey: 'subtitleApps',
  section: 'settings.subtitleApps',
  provider: 'subtitleapp',
  anchor: 'subtitles',
  legend: 'ConnectionsSubtitles',
  loadError: 'SubtitlesLoadError',
  allConnected: 'ConnectionsSubtitlesAllConnected',
  deleteMessage: 'SubtitlesDeleteMessage',
  isSingle: true,
  actions: {
    fetch: fetchSubtitleApps,
    fetchSchema: fetchSubtitleAppSchema,
    selectSchema: selectSubtitleAppSchema,
    setValue: setSubtitleAppValue,
    setFieldValue: setSubtitleAppFieldValue,
    save: saveSubtitleApp,
    cancelSave: cancelSaveSubtitleApp,
    remove: deleteSubtitleApp,
    test: testSubtitleApp,
    cancelTest: cancelTestSubtitleApp,
  } as unknown as ProviderConnection['actions'],
  fieldLabel,
};

function SubtitlesSection() {
  return <ProviderSection connection={subtitleApps} />;
}

export default SubtitlesSection;
