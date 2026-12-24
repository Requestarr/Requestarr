import { ComponentType, ReactNode, useMemo } from 'react';
import { useSelector } from 'react-redux';
import AppState from 'App/State/AppState';
import createProviderSettingsSelector from 'Store/Selectors/createProviderSettingsSelector';
import { ProviderField } from 'typings/MediaManager';

// A setting as Servarr's selectSettings gives it: its value, with what validation found.
interface Setting<T> {
  value: T;
  errors: object[];
  warnings: object[];
}

export interface ProviderItem {
  id?: Setting<number>;
  name: Setting<string>;
  enable: Setting<boolean>;
  implementation: Setting<string>;
  implementationName: string;
  fields: (ProviderField & { errors: object[]; pending: boolean })[];
}

export function fieldValue(item: ProviderItem, name: string) {
  return item.fields.find((field) => field.name === name)?.value;
}

export interface ProviderSettings {
  isFetching: boolean;
  error?: object;
  isSaving: boolean;
  saveError?: object | null;
  isTesting: boolean;
  validationErrors: object[];
  validationWarnings: object[];
  hasPendingChanges: boolean;
  item: ProviderItem;
}

type Action = { type: string };
type ItemAction = (payload: { id?: number }) => Action;
type CancelAction = (payload: { section: string }) => Action;
type ChangeAction = (payload: { name: string; value: unknown }) => Action;

// One kind of connection kept as Servarr providers (media servers, the subtitle app), for the parts here to show: where
// its store section, API and actions are, and what its texts say.
export interface ProviderConnection {
  stateKey: 'mediaServers' | 'subtitleApps';
  // Its section in the store.
  section: string;
  // Its resource in the API, which the fields' own actions are asked of.
  provider: string;
  // The section's anchor on the page.
  anchor: string;
  // Translation keys: the section's heading, a failed load, nothing left to add, and what deleting one does ({name}).
  legend: string;
  loadError: string;
  allConnected: string;
  deleteMessage: string;
  // Only one at a time, of whatever kind; otherwise one of each.
  isSingle: boolean;
  actions: {
    fetch: () => Action;
    fetchSchema: () => Action;
    selectSchema: (payload: { implementation: string }) => Action;
    setValue: ChangeAction;
    setFieldValue: ChangeAction;
    save: ItemAction;
    cancelSave: CancelAction;
    remove: ItemAction;
    test: ItemAction;
    cancelTest: CancelAction;
  };
  // A field's label when it's more than its name, what else a field shows, and what comes under the fields.
  fieldLabel?: (field: ProviderField) => ReactNode;
  fieldProps?: (
    field: ProviderField,
    item: ProviderItem
  ) => Record<string, unknown>;
  Extra?: ComponentType<{ item: ProviderItem }>;
}

// The provider being edited, or the new one picked from the schema (no id), with its changes, as Servarr's provider
// modals read it (createProviderSettingsSelector).
export function useProviderSettings(
  { stateKey }: ProviderConnection,
  id?: number
): ProviderSettings {
  const selector = useMemo(
    () => createProviderSettingsSelector(stateKey),
    [stateKey]
  );

  return useSelector(
    (state: AppState) => selector(state, { id }) as unknown as ProviderSettings
  );
}
