import React, { useCallback, useEffect, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import Alert from 'Components/Alert';
import FieldSet from 'Components/FieldSet';
import Form from 'Components/Form/Form';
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
import { InputChanged } from 'typings/inputs';
import translate from 'Utilities/String/translate';
import GlobalSeriesFixSetting from './GlobalSeriesFixSetting';
import SeriesFixesTable from './SeriesFixesTable';
import { SeriesFixPageModel } from './seriesFixTypes';
import SubmitFixModal from './SubmitFixModal';

const SECTION = 'general';
const selector = createSettingsSectionSelector(SECTION);

// Servarr's value action, typed: its payload creator is JavaScript.
const setValue = setGeneralSettingsValue as unknown as (
  change: InputChanged
) => {
  type: string;
};

// The global switch is one of the server's general settings: loaded, changed and saved as Servarr's General page does.
function useGlobalSwitch() {
  const dispatch = useDispatch();
  const section = useSelector(selector);

  useEffect(() => {
    dispatch(fetchGeneralSettings());

    return () => {
      dispatch(clearPendingChanges({ section: `settings.${SECTION}` }));
    };
  }, [dispatch]);

  const onInputChange = useCallback(
    (change: InputChanged) => dispatch(setValue(change)),
    [dispatch]
  );
  const onSavePress = useCallback(() => {
    dispatch(saveGeneralSettings());
  }, [dispatch]);

  return { ...section, onInputChange, onSavePress };
}

// Settings, Series Fixes: the global switch at the top, as Sonarr's settings pages put their own settings first, then
// every fix, read-only, and Submit a fix in the toolbar, as Sonarr's list pages have their Add button there.
function SeriesFixesPage() {
  const global = useGlobalSwitch();
  const { data: page, error } =
    useRequestarrApi<SeriesFixPageModel>('seriesfixes');
  const [isSubmitOpen, setIsSubmitOpen] = useState(false);
  const onSubmitOpen = useCallback(() => setIsSubmitOpen(true), []);
  const onSubmitClose = useCallback(() => setIsSubmitOpen(false), []);
  const submitButton = (
    <PageToolbarButton
      key="submit"
      label={translate('SubmitAFix')}
      iconName={icons.ADD}
      isDisabled={!page}
      onPress={onSubmitOpen}
    />
  );

  return (
    <PageContent title={translate('SettingsSeriesFixes')}>
      <SettingsToolbar
        hasPendingChanges={global.hasPendingChanges}
        isSaving={global.isSaving}
        showAdvancedSettings={false}
        additionalButtons={submitButton}
        onSavePress={global.onSavePress}
      />

      <PageContentBody>
        {global.isPopulated && (
          <Form>
            <GlobalSeriesFixSetting
              setting={global.settings.autoApplySeriesFixes}
              onInputChange={global.onInputChange}
            />
          </Form>
        )}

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
