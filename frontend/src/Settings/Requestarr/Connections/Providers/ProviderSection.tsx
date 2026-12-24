import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import AppState from 'App/State/AppState';
import FieldSet from 'Components/FieldSet';
import PageSectionContent from 'Components/Page/PageSectionContent';
import Provider from 'typings/Provider';
import translate from 'Utilities/String/translate';
import AddConnectionModal, { ChoiceGroup } from '../AddConnectionModal';
import ConnectionCard, { AddConnectionCard } from '../ConnectionCard';
import { providerLabels } from '../connectionLabels';
import EditProviderModal from './EditProviderModal';
import { ProviderConnection } from './providerConnection';
import styles from '../Connections.css';

function ProviderCard({
  item,
  onOpen,
}: {
  item: Provider;
  onOpen: (id: number) => void;
}) {
  const onPress = useCallback(() => onOpen(item.id), [item.id, onOpen]);

  return (
    <ConnectionCard
      name={item.name}
      type={item.implementationName}
      labels={providerLabels(item)}
      onPress={onPress}
    />
  );
}

// The Add modal's choices: what the schema offers that can still be connected, each with what it's for.
function useAddChoices(
  { legend, allConnected, isSingle }: ProviderConnection,
  schema: Provider[],
  items: Provider[]
) {
  return useMemo<ChoiceGroup[]>(
    () => [
      {
        legend,
        choices: schema
          .filter(
            (s) =>
              !items.some(
                (i) => isSingle || i.implementation === s.implementation
              )
          )
          .map(({ implementation }) => ({
            implementation,
            description: `Connection${implementation}Description`,
          })),
        notYet: allConnected,
      },
    ],
    [legend, allConnected, isSingle, schema, items]
  );
}

// One kind of connection, as Prowlarr's Applications settings: a card for each connected one from the provider store,
// the "+" card that adds one from the schema through the Add modal, and the edit modal.
function ProviderSection({ connection }: { connection: ProviderConnection }) {
  const { actions } = connection;
  const dispatch = useDispatch();
  const section = useSelector(
    (state: AppState) => state.settings[connection.stateKey]
  );
  const [isAdding, setIsAdding] = useState(false);
  const [editing, setEditing] = useState<{ id?: number }>();
  const choices = useAddChoices(connection, section.schema, section.items);

  useEffect(() => {
    dispatch(actions.fetch());
  }, [dispatch, actions]);

  const onAdd = useCallback(() => {
    dispatch(actions.fetchSchema());
    setIsAdding(true);
  }, [dispatch, actions]);
  const onAddClose = useCallback(() => setIsAdding(false), []);

  const onSelect = useCallback(
    (implementation: string) => {
      dispatch(actions.selectSchema({ implementation }));
      setIsAdding(false);
      setEditing({});
    },
    [dispatch, actions]
  );

  const onOpen = useCallback((id: number) => setEditing({ id }), []);
  const onEditClose = useCallback(() => setEditing(undefined), []);

  return (
    <div id={connection.anchor}>
      <FieldSet legend={translate(connection.legend)}>
        <PageSectionContent
          errorMessage={translate(connection.loadError)}
          isFetching={section.isFetching && !section.isPopulated}
          isPopulated={section.isPopulated}
          error={section.error}
        >
          <div className={styles.cards}>
            {section.items.map((item) => (
              <ProviderCard key={item.id} item={item} onOpen={onOpen} />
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

      <EditProviderModal
        connection={connection}
        isOpen={!!editing}
        id={editing?.id}
        onModalClose={onEditClose}
      />
    </div>
  );
}

export default ProviderSection;
