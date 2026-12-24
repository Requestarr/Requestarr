import React from 'react';
import { ProviderItem } from '../Providers/providerConnection';
import MediaServerLibraries from './MediaServerLibraries';
import { usePlexPass } from './plexPass';

// What a media server's form has beyond its fields: whether its account has Plex Pass, which its Editions toggle needs,
// and what each of its libraries holds.
function MediaServerExtra({ item }: { item: ProviderItem }) {
  usePlexPass(item);

  return <MediaServerLibraries item={item} />;
}

export default MediaServerExtra;
