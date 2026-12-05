import React from 'react';
import Alert from 'Components/Alert';
import Form from 'Components/Form/Form';
import Button from 'Components/Link/Button';
import ClipboardButton from 'Components/Link/ClipboardButton';
import Link from 'Components/Link/Link';
import SpinnerButton from 'Components/Link/SpinnerButton';
import Modal from 'Components/Modal/Modal';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalFooter from 'Components/Modal/ModalFooter';
import ModalHeader from 'Components/Modal/ModalHeader';
import { kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import { SeriesFixIssue, SeriesFixPageModel } from './seriesFixTypes';
import SubmitFixFields from './SubmitFixFields';
import { useFiling, useLibrary, useSubmission } from './useSubmitFix';
import styles from './SubmitFixModal.css';

const FILED_URL = /https:\/\/\S+/;

function issueText(issue: SeriesFixIssue) {
  return `${issue.title}\n\n${issue.body}`;
}

// Exactly what will be filed, with the text to copy; without the token, the reason it can only be copied.
function IssuePreview({
  issue,
  canFile,
}: {
  issue: SeriesFixIssue;
  canFile: boolean;
}) {
  return (
    <>
      {!canFile && (
        <Alert kind={kinds.WARNING}>{translate('SubmitFixNoToken')}</Alert>
      )}
      <div className={styles.issueTitle}>{issue.title}</div>
      <pre className={styles.issueBody}>{issue.body}</pre>
      <ClipboardButton value={issueText(issue)} />
    </>
  );
}

function Filed({ message }: { message: string }) {
  const url = FILED_URL.exec(message)?.[0];

  return (
    <Alert kind={kinds.SUCCESS}>
      {url ? <Link to={url}>{message}</Link> : message}
    </Alert>
  );
}

interface SubmitFixContentProps {
  page: SeriesFixPageModel;
  onClose: () => void;
}

// Submit a fix, as Sonarr's Add modals hold a form and a footer: the form, then Preview shows the issue, then Submit
// files it (or, without the token, the text is copied and filed by hand).
function SubmitFixContent({ page, onClose }: SubmitFixContentProps) {
  const { form, onChange } = useSubmission();
  const library = useLibrary(form.connectionId);
  const filing = useFiling(form);
  const { issue, problem, filed, isBusy } = filing;

  return (
    <ModalContent onModalClose={onClose}>
      <ModalHeader>{translate('SubmitAFix')}</ModalHeader>
      <ModalBody>
        {problem && <Alert kind={kinds.DANGER}>{problem}</Alert>}
        {filed && <Filed message={filed} />}
        {!filed && issue && (
          <IssuePreview issue={issue} canFile={page.canFile} />
        )}
        {!issue && (
          <Form>
            <SubmitFixFields
              form={form}
              connections={page.connections}
              titles={library.titles}
              libraryError={library.error}
              onChange={onChange}
            />
          </Form>
        )}
      </ModalBody>
      <ModalFooter>
        {issue && !filed && (
          <Button onPress={filing.onBack}>{translate('Back')}</Button>
        )}
        <Button onPress={onClose}>
          {translate(filed ? 'Close' : 'Cancel')}
        </Button>
        {!issue && (
          <SpinnerButton
            kind={kinds.PRIMARY}
            isSpinning={isBusy}
            onPress={filing.onPreview}
          >
            {translate('SubmitFixPreview')}
          </SpinnerButton>
        )}
        {issue && !filed && page.canFile && (
          <SpinnerButton
            kind={kinds.PRIMARY}
            isSpinning={isBusy}
            onPress={filing.onSubmit}
          >
            {translate('SubmitFixSubmit')}
          </SpinnerButton>
        )}
      </ModalFooter>
    </ModalContent>
  );
}

interface SubmitFixModalProps extends SubmitFixContentProps {
  isOpen: boolean;
}

function SubmitFixModal({ isOpen, ...content }: SubmitFixModalProps) {
  return (
    <Modal isOpen={isOpen} onModalClose={content.onClose}>
      {isOpen && <SubmitFixContent {...content} />}
    </Modal>
  );
}

export default SubmitFixModal;
