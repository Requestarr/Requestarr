import { useMemo } from 'react';
import { useSelector } from 'react-redux';
import AppState from 'App/State/AppState';
import createProviderSettingsSelector from 'Store/Selectors/createProviderSettingsSelector';
import { ProviderField } from 'typings/MediaManager';

// The media servers' provider section in the store (Store/Actions/Settings/mediaServers.js).
export const MEDIA_SERVERS_SECTION = 'settings.mediaServers';

// A setting as Servarr's selectSettings gives it: its value, with what validation found.
interface Setting<T> {
  value: T;
  errors: object[];
  warnings: object[];
}

export interface MediaServerItem {
  id?: Setting<number>;
  name: Setting<string>;
  enable: Setting<boolean>;
  implementation: Setting<string>;
  implementationName: string;
  fields: (ProviderField & { errors: object[]; pending: boolean })[];
}

export interface MediaServerSettings {
  isFetching: boolean;
  error?: object;
  isSaving: boolean;
  saveError?: object | null;
  isTesting: boolean;
  validationErrors: object[];
  validationWarnings: object[];
  hasPendingChanges: boolean;
  item: MediaServerItem;
}

// The media server being edited, or the new one picked from the schema (no id), with its changes, as Servarr's
// provider modals read it (createProviderSettingsSelector).
export function useMediaServerSettings(id?: number): MediaServerSettings {
  const selector = useMemo(
    () => createProviderSettingsSelector('mediaServers'),
    []
  );

  return useSelector(
    (state: AppState) =>
      selector(state, { id }) as unknown as MediaServerSettings
  );
}
