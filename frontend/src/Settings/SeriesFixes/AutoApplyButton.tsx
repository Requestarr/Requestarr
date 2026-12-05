import classNames from 'classnames';
import React from 'react';
import Icon from 'Components/Icon';
import Link from 'Components/Link/Link';
import { icons } from 'Helpers/Props';
import styles from 'Settings/AdvancedSettingsButton.css';
import translate from 'Utilities/String/translate';

interface AutoApplyButtonProps {
  isOn: boolean;
  isDisabled: boolean;
  onPress: () => void;
}

// The global series fix switch, as a toolbar toggle: Servarr's Show Advanced button (Settings/AdvancedSettingsButton),
// its icon with the same check or cross badge, so the page's top bar holds it and the list gets the page.
function AutoApplyButton({ isOn, isDisabled, onPress }: AutoApplyButtonProps) {
  return (
    <Link className={styles.button} isDisabled={isDisabled} onPress={onPress}>
      <Icon name={icons.ACTIONS} size={21} />

      <span
        className={classNames(styles.indicatorContainer, 'fa-layers fa-fw')}
      >
        <Icon
          className={styles.indicatorBackground}
          name={icons.CIRCLE}
          size={16}
        />

        <Icon
          className={isOn ? styles.enabled : styles.disabled}
          name={isOn ? icons.CHECK : icons.CLOSE}
          size={10}
        />
      </span>

      <div className={styles.labelContainer}>
        <div className={styles.label}>{translate('AutoApply')}</div>
      </div>
    </Link>
  );
}

export default AutoApplyButton;
