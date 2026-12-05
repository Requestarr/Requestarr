import React, { useCallback, useEffect, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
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
// at once, as Sonarr's Monitor toggle does, so the page has no Save button.
function useGlobalSwitch() {
  const dispatch = useDispatch();
  const section = useSelector(selector);

  useEffect(() => {
    dispatch(fetchGeneralSettings());

    return () => {
      dispatch(clearPendingChanges({ section: `settings.${SECTION}` }));
    };
  }, [dispatch]);

  const isOn = section.isPopulated
    ? section.settings.autoApplySeriesFixes.value
    : false;
  const onToggle = useCallback(() => {
    dispatch(setValue({ name: 'autoApplySeriesFixes', value: !isOn }));
    dispatch(saveGeneralSettings());
  }, [dispatch, isOn]);
  const onSavePress = useCallback(() => {
    dispatch(saveGeneralSettings());
  }, [dispatch]);

  return { ...section, isOn, onToggle, onSavePress };
}

// Settings, Series Fixes: the global switch and Submit a fix in the toolbar, as Sonarr's list pages have their Add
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
      label={translate('SubmitAFix')}
      iconName={icons.ADD}
      isDisabled={!page}
      onPress={onSubmitOpen}
    />,
  ];

  return (
    <PageContent title={translate('SettingsSeriesFixes')}>
      <SettingsToolbar
        hasPendingChanges={global.hasPendingChanges}
        isSaving={global.isSaving}
        showAdvancedSettings={false}
        showSave={false}
        additionalButtons={toolbarButtons}
        onSavePress={global.onSavePress}
      />

      <PageContentBody>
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
