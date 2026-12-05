import React, { useCallback, useState } from 'react';
import { useDispatch } from 'react-redux';
import Form from 'Components/Form/Form';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import Button from 'Components/Link/Button';
import SpinnerButton from 'Components/Link/SpinnerButton';
import Modal from 'Components/Modal/Modal';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalFooter from 'Components/Modal/ModalFooter';
import ModalHeader from 'Components/Modal/ModalHeader';
import { inputTypes, kinds } from 'Helpers/Props';
import { callApi } from 'Settings/Requestarr/requestarrApi';
import ruleText from 'Settings/SeriesFixes/ruleText';
import { InputChanged } from 'typings/inputs';
import translate from 'Utilities/String/translate';
import { titleText } from '../portalText';
import {
  PortalLanguage,
  PortalRequestDetail,
  PortalSeriesFix,
} from '../PortalTypes';
import showOutcome from '../showOutcome';
import {
  connectionDefaultText,
  FOLLOW,
  languageText,
  onOffText,
} from './titleSettingsText';
import styles from './EditTitleModal.css';

const ON = 'on';
const OFF = 'off';

// One change Save sends: the path after the request's own, and its body.
type Change = [string, object];

function fixValue(fix: PortalSeriesFix) {
  if (fix.choice === undefined) {
    return FOLLOW;
  }

  return fix.choice ? ON : OFF;
}

function languageValue(language: PortalLanguage) {
  return language.choice ?? FOLLOW;
}

// What Save sends: only what was changed, the fix first.
function changesOf(detail: PortalRequestDetail, fix: string, language: string) {
  const changes: Change[] = [];

  if (detail.seriesFix && fix !== fixValue(detail.seriesFix)) {
    changes.push(['series-fix', { on: fix === FOLLOW ? null : fix === ON }]);
  }

  if (detail.language && language !== languageValue(detail.language)) {
    changes.push([
      'language',
      { language: language === FOLLOW ? null : language },
    ]);
  }

  return changes;
}

// Each change in turn, stopping at the first one refused.
function sendInOrder(
  changes: Change[],
  send: (change: Change) => Promise<boolean>
): Promise<void> {
  const [first, ...rest] = changes;

  if (!first) {
    return Promise.resolve();
  }

  return send(first).then((isDone) =>
    isDone ? sendInOrder(rest, send) : undefined
  );
}

interface FieldProps<T> {
  setting: T;
  value: string;
  onChange: (change: InputChanged<string>) => void;
}

// Whether this title uses its fix: its connection's Apply series fixes (which it names), or set here. The fix's terms
// under it.
function SeriesFixField({
  setting,
  value,
  onChange,
}: FieldProps<PortalSeriesFix>) {
  const values = [
    {
      key: FOLLOW,
      value: connectionDefaultText(onOffText(setting.connectionDefault)),
    },
    { key: ON, value: onOffText(true) },
    { key: OFF, value: onOffText(false) },
  ];

  return (
    <FormGroup>
      <FormLabel>{translate('PortalApplySeriesFix')}</FormLabel>
      <FormInputGroup
        type={inputTypes.SELECT}
        name="seriesFix"
        value={value}
        values={values}
        helpText={ruleText(setting)}
        onChange={onChange}
      />
    </FormGroup>
  );
}

// An anime show's Dub or Sub: its Sonarr's default (which it names), or set here.
function LanguageField({
  setting,
  value,
  onChange,
}: FieldProps<PortalLanguage>) {
  const values = [
    {
      key: FOLLOW,
      value: connectionDefaultText(languageText(setting.default)),
    },
    { key: 'dub', value: languageText('dub') },
    { key: 'sub', value: languageText('sub') },
  ];

  return (
    <FormGroup>
      <FormLabel>{translate('PortalLanguage')}</FormLabel>
      <FormInputGroup
        type={inputTypes.SELECT}
        name="language"
        value={value}
        values={values}
        helpTextWarning={translate('PortalLanguageHelpTextWarning')}
        onChange={onChange}
      />
    </FormGroup>
  );
}

interface FooterProps {
  isSaving: boolean;
  onRemove?: () => void;
  onClose: () => void;
  onSave: () => void;
}

function EditTitleFooter({ isSaving, onRemove, onClose, onSave }: FooterProps) {
  return (
    <ModalFooter>
      {onRemove && (
        <Button
          className={styles.deleteButton}
          kind={kinds.DANGER}
          isDisabled={isSaving}
          onPress={onRemove}
        >
          {translate('PortalRemoveSeriesFix')}
        </Button>
      )}
      <Button onPress={onClose}>{translate('Cancel')}</Button>
      <SpinnerButton
        kind={kinds.PRIMARY}
        isSpinning={isSaving}
        onPress={onSave}
      >
        {translate('Save')}
      </SpinnerButton>
    </ModalFooter>
  );
}

// Saves each change in turn, each answer in the sidebar's messages, then shows the page as it is now and closes.
function useSendChanges(
  requestId: number,
  onDone: () => void,
  onClose: () => void
) {
  const dispatch = useDispatch();
  const [isSaving, setIsSaving] = useState(false);
  const send = useCallback(
    ([path, body]: Change) => {
      const report = (isDone: boolean, message: string) => {
        showOutcome(dispatch, `title-${path}`, { isDone, message });
        return isDone;
      };

      return callApi<{ message: string }>(
        `/portal/requests/${requestId}/${path}`,
        'POST',
        body
      ).then(
        (answer) => report(true, answer.message),
        (failure: Error) => report(false, failure.message)
      );
    },
    [dispatch, requestId]
  );
  const finish = useCallback(
    (changes: Change[]) => {
      setIsSaving(true);
      sendInOrder(changes, send).then(() => {
        setIsSaving(false);
        onDone();
        onClose();
      });
    },
    [send, onDone, onClose]
  );

  return { isSaving, finish };
}

interface EditTitleModalProps {
  isOpen: boolean;
  detail: PortalRequestDetail;
  onClose: () => void;
  onDone: () => void;
}

// The title's own settings, as Sonarr's Edit Series window holds a series' own: its series fix and an anime show's
// language, each overriding what it would otherwise follow. Remove on the left for a fix an admin added before fixes
// shipped, then Cancel and Save, as Sonarr's has Delete, Cancel and Save.
function EditTitleContent({
  detail,
  onClose,
  onDone,
}: Omit<EditTitleModalProps, 'isOpen'>) {
  const { request, seriesFix, language } = detail;
  const [fix, setFix] = useState(seriesFix ? fixValue(seriesFix) : FOLLOW);
  const [languageChoice, setLanguageChoice] = useState(
    language ? languageValue(language) : FOLLOW
  );
  const { isSaving, finish } = useSendChanges(request.id, onDone, onClose);
  const onSave = useCallback(
    () => finish(changesOf(detail, fix, languageChoice)),
    [finish, detail, fix, languageChoice]
  );
  const onRemove = useCallback(
    () => finish([['series-fix/remove', {}]]),
    [finish]
  );
  const onFixChange = useCallback(
    ({ value }: InputChanged<string>) => setFix(value),
    []
  );
  const onLanguageChange = useCallback(
    ({ value }: InputChanged<string>) => setLanguageChoice(value),
    []
  );

  return (
    <ModalContent onModalClose={onClose}>
      <ModalHeader>
        {translate('PortalEditTitleHeader', { title: titleText(request) })}
      </ModalHeader>

      <ModalBody>
        <Form>
          {seriesFix && (
            <SeriesFixField
              setting={seriesFix}
              value={fix}
              onChange={onFixChange}
            />
          )}
          {language && (
            <LanguageField
              setting={language}
              value={languageChoice}
              onChange={onLanguageChange}
            />
          )}
        </Form>
      </ModalBody>

      <EditTitleFooter
        isSaving={isSaving}
        onRemove={seriesFix?.added ? onRemove : undefined}
        onClose={onClose}
        onSave={onSave}
      />
    </ModalContent>
  );
}

function EditTitleModal({ isOpen, ...content }: EditTitleModalProps) {
  return (
    <Modal isOpen={isOpen} onModalClose={content.onClose}>
      {isOpen && <EditTitleContent {...content} />}
    </Modal>
  );
}

export default EditTitleModal;
