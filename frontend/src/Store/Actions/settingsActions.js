import { createAction } from 'redux-actions';
import { handleThunks } from 'Store/thunks';
import createHandleActions from './Creators/createHandleActions';
import development from './Settings/development';
import general from './Settings/general';
import mediaManagers from './Settings/mediaManagers';
import mediaServers from './Settings/mediaServers';
import requestarr from './Settings/requestarr';
import subtitleApps from './Settings/subtitleApps';
import ui from './Settings/ui';

export * from './Settings/general';
export * from './Settings/mediaManagers';
export * from './Settings/mediaServers';
export * from './Settings/requestarr';
export * from './Settings/subtitleApps';
export * from './Settings/development';
export * from './Settings/ui';

//
// Variables

export const section = 'settings';

//
// State

export const defaultState = {
  advancedSettings: false,

  general: general.defaultState,
  mediaManagers: mediaManagers.defaultState,
  mediaServers: mediaServers.defaultState,
  requestarr: requestarr.defaultState,
  subtitleApps: subtitleApps.defaultState,
  development: development.defaultState,
  ui: ui.defaultState
};

export const persistState = [
  'settings.advancedSettings'
];

//
// Actions Types

export const TOGGLE_ADVANCED_SETTINGS = 'settings/toggleAdvancedSettings';

//
// Action Creators

export const toggleAdvancedSettings = createAction(TOGGLE_ADVANCED_SETTINGS);

//
// Action Handlers

export const actionHandlers = handleThunks({
  ...general.actionHandlers,
  ...mediaManagers.actionHandlers,
  ...mediaServers.actionHandlers,
  ...requestarr.actionHandlers,
  ...subtitleApps.actionHandlers,
  ...development.actionHandlers,
  ...ui.actionHandlers
});

//
// Reducers

export const reducers = createHandleActions({

  [TOGGLE_ADVANCED_SETTINGS]: (state, { payload }) => {
    return Object.assign({}, state, { advancedSettings: !state.advancedSettings });
  },

  ...general.reducers,
  ...mediaManagers.reducers,
  ...mediaServers.reducers,
  ...requestarr.reducers,
  ...subtitleApps.reducers,
  ...development.reducers,
  ...ui.reducers

}, defaultState, section);
