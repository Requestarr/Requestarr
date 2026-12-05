import React, { useCallback, useEffect, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import AppState from 'App/State/AppState';
import Alert from 'Components/Alert';
import FieldSet from 'Components/FieldSet';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import { icons, kinds } from 'Helpers/Props';
import SettingsToolbar from 'Settings/Requestarr/settingsToolbar';
import useRequestarrApi from 'Settings/Requestarr/useRequestarrApi';
import { clearPendingChanges } from 'Store/Actions/baseActions';
import {
  fetchGeneralSettings,
  saveGeneralSettings,
  setGeneralSettingsValue,
} from 'Store/Actions/settingsActions';
import createSettingsSectionSelector from 'Store/Selectors/createSettingsSectionSelector';
import getErrorMessage from 'Utilities/Object/getErrorMessage';
import translate from 'Utilities/String/translate';
import AutoApplyButton from './AutoApplyButton';
import SeriesFixesTable from './SeriesFixesTable';
import { SeriesFixPageModel } from './seriesFixTypes';
import SubmitFixModal from './SubmitFixModal';

const SECTION = 'general';
const selector = createSettingsSectionSelector(SECTION);

// Servarr's value action, typed: its payload creator is JavaScript.
const setValue = setGeneralSettingsValue as unknown as (change: {
  name: string;
  value: boolean;
}) => {
  type: string;
};

// The global switch is one of the server's general settings, loaded as Servarr's General page does. A press saves it
// at once, as Sonarr's Monitor toggle does, so the page has no Save button. The button shows the server's value, and the
// new one only while it saves, so a save that fails leaves it as it was, with the reason above the list.
function useGlobalSwitch() {
  const dispatch = useDispatch();
  const section = useSelector(selector);
  const saved = useSelector(
    (state: AppState) => state.settings.general.item.autoApplySeriesFixes
  );

  useEffect(() => {
    dispatch(fetchGeneralSettings());

    return () => {
      dispatch(clearPendingChanges({ section: `settings.${SECTION}` }));
    };
  }, [dispatch]);

  const isOn =
    section.isPopulated &&
    (section.isSaving ? section.settings.autoApplySeriesFixes.value : saved);
  const failure = section.saveError
    ? getErrorMessage(section.saveError, translate('AutoApplyNotSaved'))
    : null;
  const onToggle = useCallback(() => {
    dispatch(setValue({ name: 'autoApplySeriesFixes', value: !isOn }));
    dispatch(saveGeneralSettings());
  }, [dispatch, isOn]);

  return { ...section, isOn, failure, onToggle };
}

// Settings, Series Fixes: the global switch and Submit Fix in the toolbar, as Sonarr's list pages have their Add
// button there, and every fix, read-only, filling the page.
function SeriesFixesPage() {
  const global = useGlobalSwitch();
  const { data: page, error } =
    useRequestarrApi<SeriesFixPageModel>('seriesfixes');
  const [isSubmitOpen, setIsSubmitOpen] = useState(false);
  const onSubmitOpen = useCallback(() => setIsSubmitOpen(true), []);
  const onSubmitClose = useCallback(() => setIsSubmitOpen(false), []);
  const toolbarButtons = [
    <AutoApplyButton
      key="autoApply"
      isOn={global.isOn}
      isDisabled={!global.isPopulated || global.isSaving}
      onPress={global.onToggle}
    />,
    <PageToolbarButton
      key="submit"
      label={translate('SubmitFix')}
      iconName={icons.ADD}
      isDisabled={!page}
      onPress={onSubmitOpen}
    />,
  ];

  return (
    <PageContent title={translate('SettingsSeriesFixes')}>
      <SettingsToolbar
        hasPendingChanges={false}
        isSaving={global.isSaving}
        showAdvancedSettings={false}
        showSave={false}
        additionalButtons={toolbarButtons}
        onSavePress={global.onToggle}
      />

      <PageContentBody>
        {global.failure && <Alert kind={kinds.DANGER}>{global.failure}</Alert>}

        <FieldSet legend={translate('SeriesFixesShipped')}>
          {error && <Alert kind={kinds.DANGER}>{error}</Alert>}
          {!page && !error && <LoadingIndicator />}
          {page && <SeriesFixesTable fixes={page.fixes} />}
        </FieldSet>
      </PageContentBody>

      {page && (
        <SubmitFixModal
          isOpen={isSubmitOpen}
          page={page}
          onClose={onSubmitClose}
        />
      )}
    </PageContent>
  );
}

export default SeriesFixesPage;
