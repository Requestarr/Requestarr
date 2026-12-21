import React from 'react';
import FieldSet from 'Components/FieldSet';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import { inputTypes } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import { MediaManagerItem } from './mediaManagerSettings';

type Field = MediaManagerItem['fields'][number];

// The schema's two fields a tier (BackendSettings on the server): upgradeTo{tier} and upgradeWithin{tier}.
const MOVE_UP = 'upgradeTo';
const WITHIN = 'upgradeWithin';

interface SettingChange {
  name: string;
  value: unknown;
}

interface UpgradeRowsProps {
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
// the tier, and the better-copies toggle beside it.
function UpgradeRows({ fields, locked, onChange }: UpgradeRowsProps) {
  const tiers = fields
    .filter((field) => field.name.startsWith(MOVE_UP))
    .map((field) => field.name.slice(MOVE_UP.length));

  if (!tiers.length) {
    return null;
  }

  const fieldOf = (name: string) => fields.find((f) => f.name === name);

  return (
    <FieldSet legend={translate('InstanceUpgrades')}>
      {tiers.map((tier) => {
        const moveUp = fieldOf(`${MOVE_UP}${tier}`) as Field;
        const within = fieldOf(`${WITHIN}${tier}`);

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
    </FieldSet>
  );
}

export default UpgradeRows;
