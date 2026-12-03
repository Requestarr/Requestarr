import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import AppState from 'App/State/AppState';
import FieldSet from 'Components/FieldSet';
import PageSectionContent from 'Components/Page/PageSectionContent';
import {
  fetchMediaServers,
  fetchMediaServerSchema,
  selectMediaServerSchema,
} from 'Store/Actions/settingsActions';
import MediaServer from 'typings/MediaServer';
import translate from 'Utilities/String/translate';
import AddConnectionModal, { ChoiceGroup } from '../AddConnectionModal';
import ConnectionCard, { AddConnectionCard } from '../ConnectionCard';
import { mediaServerLabels } from '../connectionLabels';
import EditMediaServerModal from './EditMediaServerModal';
import styles from '../Connections.css';

function MediaServerCard({
  item,
  onOpen,
}: {
  item: MediaServer;
  onOpen: (id: number) => void;
}) {
  const onPress = useCallback(() => onOpen(item.id), [item.id, onOpen]);

  return (
    <ConnectionCard
      name={item.name}
      type={item.implementationName}
      labels={mediaServerLabels(item)}
      onPress={onPress}
    />
  );
}

// The Add modal's choices: what the schema offers that isn't connected yet (one of each kind), each with what it's for.
function useAddChoices(schema: MediaServer[], items: MediaServer[]) {
  return useMemo<ChoiceGroup[]>(
    () => [
      {
        legend: 'ConnectionsMediaServers',
        choices: schema
          .filter(
            (s) => !items.some((i) => i.implementation === s.implementation)
          )
          .map(({ implementation }) => ({
            implementation,
            description: `Connection${implementation}Description`,
          })),
        notYet: 'ConnectionsMediaServersAllConnected',
      },
    ],
    [schema, items]
  );
}

// Plex, as Prowlarr's Applications settings: a card for the connected server from the provider store, the "+" card
// that adds one from the schema through the Add modal, and the edit modal.
export function MediaServersSection() {
  const dispatch = useDispatch();
  const section = useSelector((state: AppState) => state.settings.mediaServers);
  const [isAdding, setIsAdding] = useState(false);
  const [editing, setEditing] = useState<{ id?: number }>();
  const choices = useAddChoices(section.schema, section.items);

  useEffect(() => {
    dispatch(fetchMediaServers());
  }, [dispatch]);

  const onAdd = useCallback(() => {
    dispatch(fetchMediaServerSchema());
    setIsAdding(true);
  }, [dispatch]);
  const onAddClose = useCallback(() => setIsAdding(false), []);

  const onSelect = useCallback(
    (implementation: string) => {
      dispatch(selectMediaServerSchema({ implementation }));
      setIsAdding(false);
      setEditing({});
    },
    [dispatch]
  );

  const onOpen = useCallback((id: number) => setEditing({ id }), []);
  const onEditClose = useCallback(() => setEditing(undefined), []);

  return (
    <div id="media-servers">
      <FieldSet legend={translate('ConnectionsMediaServers')}>
        <PageSectionContent
          errorMessage={translate('MediaServersLoadError')}
          isFetching={section.isFetching && !section.isPopulated}
          isPopulated={section.isPopulated}
          error={section.error}
        >
          <div className={styles.cards}>
            {section.items.map((item) => (
              <MediaServerCard key={item.id} item={item} onOpen={onOpen} />
            ))}

            <AddConnectionCard onPress={onAdd} />
          </div>
        </PageSectionContent>
      </FieldSet>

      <AddConnectionModal
        isOpen={isAdding}
        isLoading={!section.isSchemaPopulated}
        groups={choices}
        onSelect={onSelect}
        onClose={onAddClose}
      />

      <EditMediaServerModal
        isOpen={!!editing}
        id={editing?.id}
        onModalClose={onEditClose}
      />
    </div>
  );
}
