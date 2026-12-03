import ModelBase from 'App/ModelBase';
import { ProviderField } from 'typings/MediaManager';

// A media server (Plex), as the media servers' provider API sends it.
interface MediaServer extends ModelBase {
  name: string;
  enable: boolean;
  implementation: string;
  implementationName: string;
  configContract: string;
  fields: ProviderField[];
  tags: number[];
}

export default MediaServer;
