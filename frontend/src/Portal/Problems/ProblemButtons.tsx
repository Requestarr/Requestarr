import React, { useCallback, useState } from 'react';
import Button from 'Components/Link/Button';
import SpinnerButton from 'Components/Link/SpinnerButton';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import { kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import { PortalMediaServerProblem } from '../PortalTypes';
import { PortalAction } from '../usePortalAction';
import { PROBLEMS } from './ProblemsToolbar';

interface ProblemButtonsProps {
  problem: PortalMediaServerProblem;
  action: PortalAction;
}

// Its fix, which asks first when the admin has to decide something. None when nothing here can help.
export function FixButton({ problem, action }: ProblemButtonsProps) {
  const { id, title, button, question, isFixing } = problem;
  const [isAsking, setIsAsking] = useState(false);
  const onClose = useCallback(() => setIsAsking(false), []);
  const onFix = useCallback(() => {
    onClose();
    action.act(`${PROBLEMS}/${id}/fix`);
  }, [action, id, onClose]);
  const onAsk = useCallback(() => setIsAsking(true), []);

  if (!button) {
    return null;
  }

  return (
    <>
      <SpinnerButton isSpinning={isFixing} onPress={question ? onAsk : onFix}>
        {button}
      </SpinnerButton>

      <ConfirmModal
        isOpen={isAsking}
        kind={kinds.DANGER}
        title={title}
        message={question ?? ''}
        confirmLabel={button}
        onConfirm={onFix}
        onCancel={onClose}
      />
    </>
  );
}

// Hides it for good, or brings it back.
export function IgnoreButton({ problem, action }: ProblemButtonsProps) {
  const { id, isFixing, isIgnored } = problem;
  const onPress = useCallback(
    () =>
      action.act(`${PROBLEMS}/${id}/${isIgnored ? 'stop-ignoring' : 'ignore'}`),
    [action, id, isIgnored]
  );

  return (
    <Button isDisabled={isFixing} onPress={onPress}>
      {translate(isIgnored ? 'PortalStopIgnoring' : 'PortalIgnore')}
    </Button>
  );
}
