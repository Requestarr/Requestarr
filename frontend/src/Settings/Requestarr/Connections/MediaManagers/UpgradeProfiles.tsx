import React, { useEffect, useState } from 'react';
import FormGroup from 'Components/Form/FormGroup';
import FormInputHelpText from 'Components/Form/FormInputHelpText';
import FormLabel from 'Components/Form/FormLabel';
import { callApi } from 'Settings/Requestarr/requestarrApi';
import translate from 'Utilities/String/translate';

// A quality profile Requestarr made there for /upgrade (UpgradeProfileUse on the server).
interface UpgradeProfile {
  name: string;
  titles: number;
}

function titlesText(titles: number) {
  return titles === 1
    ? translate('InstanceUpgradeTitle')
    : translate('InstanceUpgradeTitles', { count: titles });
}

interface UpgradeProfilesProps {
  id: number;
}

// The quality profiles Requestarr made in the app, with how many titles are on each. Nothing while there are none.
function UpgradeProfiles({ id }: UpgradeProfilesProps) {
  const [profiles, setProfiles] = useState<UpgradeProfile[]>([]);

  useEffect(() => {
    callApi<UpgradeProfile[]>(`/mediamanager/${id}/upgradeprofiles`).then(
      setProfiles
    );
  }, [id]);

  if (!profiles.length) {
    return null;
  }

  return (
    <FormGroup>
      <FormLabel>{translate('InstanceUpgradeProfiles')}</FormLabel>
      <div>
        {profiles.map(({ name, titles }) => (
          <FormInputHelpText
            key={name}
            text={translate('InstanceUpgradeProfile', {
              name,
              titles: titlesText(titles),
            })}
          />
        ))}
      </div>
    </FormGroup>
  );
}

export default UpgradeProfiles;
