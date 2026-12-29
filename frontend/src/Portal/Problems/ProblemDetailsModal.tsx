import React, { ReactNode } from 'react';
import DescriptionList from 'Components/DescriptionList/DescriptionList';
import DescriptionListItem from 'Components/DescriptionList/DescriptionListItem';
import Button from 'Components/Link/Button';
import Link from 'Components/Link/Link';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import Modal from 'Components/Modal/Modal';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalFooter from 'Components/Modal/ModalFooter';
import ModalHeader from 'Components/Modal/ModalHeader';
import translate from 'Utilities/String/translate';
import useDateText from '../Components/useDateText';
import { titleTypeText } from '../portalText';
import {
  PortalMediaServerProblem,
  PortalMediaServerProblemDetails,
} from '../PortalTypes';
import usePortal from '../usePortal';
import { PortalAction } from '../usePortalAction';
import { FixButton, IgnoreButton } from './ProblemButtons';
import { PROBLEMS } from './ProblemsToolbar';
import styles from '../Portal.css';

interface ProblemDetailsProps {
  problem: PortalMediaServerProblem;
  server: string;
}

interface ProblemDetailsModalProps extends ProblemDetailsProps {
  isOpen: boolean;
  action: PortalAction;
  onModalClose: () => void;
}

// Each on its own line; nothing for none.
function lines(...texts: (string | null | undefined)[]): ReactNode {
  const said = texts.filter(Boolean);

  return said.length
    ? said.map((text) => <div key={text}>{text}</div>)
    : undefined;
}

function Links({
  details,
  server,
}: {
  details: PortalMediaServerProblemDetails;
  server: string;
}) {
  return (
    <div className={styles.links}>
      {!!details.appUrl && <Link to={details.appUrl}>{details.app}</Link>}
      {!!details.serverUrl && <Link to={details.serverUrl}>{server}</Link>}
    </div>
  );
}

// What's known besides the row itself, read as the window opens.
function MoreDetails({ problem, server }: ProblemDetailsProps) {
  const { data, hasError } = usePortal<PortalMediaServerProblemDetails>(
    `${PROBLEMS}/${problem.id}`
  );
  const dateText = useDateText();

  if (!data) {
    return hasError ? null : <LoadingIndicator />;
  }

  const items: [string, ReactNode][] = [
    [translate('PortalProblemFiles'), lines(problem.why, ...data.sides)],
    [translate('Folder'), data.folder],
    [translate('Files'), lines(...data.files)],
    [translate('PortalProblemIn', { server }), data.shownAs],
    [
      translate('PortalLastTried'),
      data.tried && lines(dateText(data.tried), problem.reason),
    ],
    [
      translate('PortalLinks'),
      (data.appUrl || data.serverUrl) && (
        <Links details={data} server={server} />
      ),
    ],
  ];

  return (
    <DescriptionList>
      {items
        .filter(([, value]) => value)
        .map(([title, value]) => (
          <DescriptionListItem key={title} title={title} data={value} />
        ))}
    </DescriptionList>
  );
}

// One problem in full, as Sonarr's Activity, then History shows an event's details.
function ProblemDetailsModal({
  problem,
  server,
  isOpen,
  action,
  onModalClose,
}: ProblemDetailsModalProps) {
  return (
    <Modal isOpen={isOpen} onModalClose={onModalClose}>
      <ModalContent onModalClose={onModalClose}>
        <ModalHeader>{problem.title}</ModalHeader>

        <ModalBody>
          <DescriptionList>
            <DescriptionListItem
              title={translate('PortalType')}
              data={titleTypeText(problem.contentType)}
            />
            <DescriptionListItem
              title={translate('PortalProblem')}
              data={lines(problem.problem, problem.says)}
            />
            {!!problem.askedBy && (
              <DescriptionListItem
                title={translate('PortalAskedBy')}
                data={problem.askedBy}
              />
            )}
            {!!problem.plan && (
              <DescriptionListItem
                title={translate(
                  problem.button ? 'PortalFixPlan' : 'PortalWhatToDo'
                )}
                data={problem.plan}
              />
            )}
          </DescriptionList>

          <MoreDetails problem={problem} server={server} />
        </ModalBody>

        <ModalFooter>
          <IgnoreButton problem={problem} action={action} />
          {!problem.isIgnored && (
            <FixButton problem={problem} action={action} />
          )}
          <Button onPress={onModalClose}>{translate('Close')}</Button>
        </ModalFooter>
      </ModalContent>
    </Modal>
  );
}

export default ProblemDetailsModal;
