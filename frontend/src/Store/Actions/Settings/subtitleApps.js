import { createAction } from 'redux-actions';
import { sortDirections } from 'Helpers/Props';
import createFetchHandler from 'Store/Actions/Creators/createFetchHandler';
import createFetchSchemaHandler from 'Store/Actions/Creators/createFetchSchemaHandler';
import createRemoveItemHandler from 'Store/Actions/Creators/createRemoveItemHandler';
import createSaveProviderHandler, { createCancelSaveProviderHandler } from 'Store/Actions/Creators/createSaveProviderHandler';
import createTestProviderHandler, { createCancelTestProviderHandler } from 'Store/Actions/Creators/createTestProviderHandler';
import createSetProviderFieldValueReducer from 'Store/Actions/Creators/Reducers/createSetProviderFieldValueReducer';
import createSetSettingValueReducer from 'Store/Actions/Creators/Reducers/createSetSettingValueReducer';
import { createThunk } from 'Store/thunks';
import selectProviderSchema from 'Utilities/State/selectProviderSchema';

// Requestarr's subtitle app (Bazarr), as Prowlarr's Store/Actions/Settings/applications.js keeps its applications:
// Servarr's provider handlers at /subtitleapp, with Delete. One at a time, so there's no bulk edit or bulk delete.

//
// Variables

const section = 'settings.subtitleApps';
const url = '/subtitleapp';

//
// Actions Types

export const FETCH_SUBTITLE_APPS = 'settings/subtitleApps/fetchSubtitleApps';
export const FETCH_SUBTITLE_APP_SCHEMA = 'settings/subtitleApps/fetchSubtitleAppSchema';
export const SELECT_SUBTITLE_APP_SCHEMA = 'settings/subtitleApps/selectSubtitleAppSchema';
export const SET_SUBTITLE_APP_VALUE = 'settings/subtitleApps/setSubtitleAppValue';
export const SET_SUBTITLE_APP_FIELD_VALUE = 'settings/subtitleApps/setSubtitleAppFieldValue';
export const SAVE_SUBTITLE_APP = 'settings/subtitleApps/saveSubtitleApp';
export const CANCEL_SAVE_SUBTITLE_APP = 'settings/subtitleApps/cancelSaveSubtitleApp';
export const DELETE_SUBTITLE_APP = 'settings/subtitleApps/deleteSubtitleApp';
export const TEST_SUBTITLE_APP = 'settings/subtitleApps/testSubtitleApp';
export const CANCEL_TEST_SUBTITLE_APP = 'settings/subtitleApps/cancelTestSubtitleApp';

//
// Action Creators

export const fetchSubtitleApps = createThunk(FETCH_SUBTITLE_APPS);
export const fetchSubtitleAppSchema = createThunk(FETCH_SUBTITLE_APP_SCHEMA);
export const selectSubtitleAppSchema = createAction(SELECT_SUBTITLE_APP_SCHEMA);

export const saveSubtitleApp = createThunk(SAVE_SUBTITLE_APP);
export const cancelSaveSubtitleApp = createThunk(CANCEL_SAVE_SUBTITLE_APP);
export const deleteSubtitleApp = createThunk(DELETE_SUBTITLE_APP);
export const testSubtitleApp = createThunk(TEST_SUBTITLE_APP);
export const cancelTestSubtitleApp = createThunk(CANCEL_TEST_SUBTITLE_APP);

export const setSubtitleAppValue = createAction(SET_SUBTITLE_APP_VALUE, (payload) => {
  return {
    section,
    ...payload
  };
});

export const setSubtitleAppFieldValue = createAction(SET_SUBTITLE_APP_FIELD_VALUE, (payload) => {
  return {
    section,
    ...payload
  };
});

//
// Details

export default {

  //
  // State

  defaultState: {
    isFetching: false,
    isPopulated: false,
    error: null,
    isSchemaFetching: false,
    isSchemaPopulated: false,
    schemaError: null,
    schema: [],
    selectedSchema: {},
    isSaving: false,
    saveError: null,
    isDeleting: false,
    deleteError: null,
    isTesting: false,
    items: [],
    pendingChanges: {},
    sortKey: 'name',
    sortDirection: sortDirections.ASCENDING
  },

  //
  // Action Handlers

  actionHandlers: {
    [FETCH_SUBTITLE_APPS]: createFetchHandler(section, url),
    [FETCH_SUBTITLE_APP_SCHEMA]: createFetchSchemaHandler(section, `${url}/schema`),

    [SAVE_SUBTITLE_APP]: createSaveProviderHandler(section, url),
    [CANCEL_SAVE_SUBTITLE_APP]: createCancelSaveProviderHandler(section),
    [DELETE_SUBTITLE_APP]: createRemoveItemHandler(section, url),
    [TEST_SUBTITLE_APP]: createTestProviderHandler(section, url),
    [CANCEL_TEST_SUBTITLE_APP]: createCancelTestProviderHandler(section)
  },

  //
  // Reducers

  reducers: {
    [SET_SUBTITLE_APP_VALUE]: createSetSettingValueReducer(section),
    [SET_SUBTITLE_APP_FIELD_VALUE]: createSetProviderFieldValueReducer(section),

    [SELECT_SUBTITLE_APP_SCHEMA]: (state, { payload }) => {
      return selectProviderSchema(state, section, payload, (selectedSchema) => {
        selectedSchema.name = selectedSchema.implementationName;
        selectedSchema.enable = true;

        return selectedSchema;
      });
    }
  }

};
