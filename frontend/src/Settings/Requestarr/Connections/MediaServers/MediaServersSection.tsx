import React from 'react';
import {
  cancelSaveMediaServer,
  cancelTestMediaServer,
  deleteMediaServer,
  fetchMediaServers,
  fetchMediaServerSchema,
  saveMediaServer,
  selectMediaServerSchema,
  setMediaServerFieldValue,
  setMediaServerValue,
  testMediaServer,
} from 'Store/Actions/settingsActions';
import { ProviderConnection } from '../Providers/providerConnection';
import ProviderSection from '../Providers/ProviderSection';
import MediaServerExtra from './MediaServerExtra';
import { editionsProps } from './plexPass';

// One of each kind (Plex); under the fields, what each of its libraries holds. The actions are Servarr's, in JavaScript.
const mediaServers: ProviderConnection = {
  stateKey: 'mediaServers',
  section: 'settings.mediaServers',
  provider: 'mediaserver',
  anchor: 'media-servers',
  legend: 'ConnectionsMediaServers',
  loadError: 'MediaServersLoadError',
  allConnected: 'ConnectionsMediaServersAllConnected',
  deleteMessage: 'MediaServerDeleteMessage',
  isSingle: false,
  actions: {
    fetch: fetchMediaServers,
    fetchSchema: fetchMediaServerSchema,
    selectSchema: selectMediaServerSchema,
    setValue: setMediaServerValue,
    setFieldValue: setMediaServerFieldValue,
    save: saveMediaServer,
    cancelSave: cancelSaveMediaServer,
    remove: deleteMediaServer,
    test: testMediaServer,
    cancelTest: cancelTestMediaServer,
  } as unknown as ProviderConnection['actions'],
  fieldProps: editionsProps,
  Extra: MediaServerExtra,
};

function MediaServersSection() {
  return <ProviderSection connection={mediaServers} />;
}

export default MediaServersSection;
