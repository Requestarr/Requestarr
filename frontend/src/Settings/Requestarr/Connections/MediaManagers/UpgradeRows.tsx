import React from 'react';
import FieldSet from 'Components/FieldSet';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import { inputTypes } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import { MediaManagerItem } from './mediaManagerSettings';
import UpgradeProfiles from './UpgradeProfiles';

type Field = MediaManagerItem['fields'][number];

// The schema's two fields a tier (BackendSettings on the server): upgradeTo{tier} and upgradeWithin{tier}.
const MOVE_UP = 'upgradeTo';
const WITHIN = 'upgradeWithin';
const GIVE_UP_DAYS = 'upgradeGiveUpDays';
const MAX_GIVE_UP_DAYS = 365;

interface SettingChange {
  name: string;
  value: unknown;
}

interface UpgradeRowsProps {
  id?: number;
  fields: Field[];
  locked: object;
  onChange: (change: SettingChange) => void;
}

function choicesOf(field: Field) {
  return (field.selectOptions ?? []).map((option) => ({
    key: option.value,
    value: option.name,
  }));
}

// What a member's /upgrade may do, a row a tier as Sonarr's quality profile lists its qualities: moving a title up into
// the tier, and the better-copies toggle beside it. Then how long an upgrade waits, and the profiles upgrades made there.
function UpgradeRows({ id, fields, locked, onChange }: UpgradeRowsProps) {
  const moveUps = fields.filter((field) => field.name.startsWith(MOVE_UP));
  const giveUp = fields.find((field) => field.name === GIVE_UP_DAYS);

  if (!moveUps.length) {
    return null;
  }

  return (
    <FieldSet legend={translate('InstanceUpgrades')}>
      {moveUps.map((moveUp) => {
        const tier = moveUp.name.slice(MOVE_UP.length);
        const within = fields.find(
          (field) => field.name === `${WITHIN}${tier}`
        );

        return (
          <FormGroup key={tier}>
            <FormLabel>{tier}</FormLabel>
            <div>
              <FormInputGroup
                type={inputTypes.SELECT}
                name={moveUp.name}
                value={moveUp.value}
                values={choicesOf(moveUp)}
                helpText={moveUp.label}
                {...locked}
                onChange={onChange}
              />
              {within && (
                <FormInputGroup
                  type={inputTypes.CHECK}
                  name={within.name}
                  value={within.value}
                  helpText={within.label}
                  {...locked}
                  onChange={onChange}
                />
              )}
            </div>
          </FormGroup>
        );
      })}

      {giveUp && (
        <FormGroup>
          <FormLabel>{giveUp.label}</FormLabel>
          <FormInputGroup
            type={inputTypes.NUMBER}
            name={giveUp.name}
            value={giveUp.value}
            min={1}
            max={MAX_GIVE_UP_DAYS}
            {...locked}
            onChange={onChange}
          />
        </FormGroup>
      )}

      {id ? <UpgradeProfiles id={id} /> : null}
    </FieldSet>
  );
}

export default UpgradeRows;
