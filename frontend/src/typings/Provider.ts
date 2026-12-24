import ModelBase from 'App/ModelBase';
import { ProviderField } from 'typings/MediaManager';

// A media server (Plex) or subtitle app (Bazarr), as its provider API sends it.
interface Provider extends ModelBase {
  name: string;
  enable: boolean;
  implementation: string;
  implementationName: string;
  configContract: string;
  fields: ProviderField[];
  tags: number[];
}

export default Provider;
