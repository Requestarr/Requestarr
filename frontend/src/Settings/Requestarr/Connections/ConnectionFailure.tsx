import React, { useEffect, useRef } from 'react';
import Alert from 'Components/Alert';
import { kinds } from 'Helpers/Props';

interface FailedRequest {
  responseJSON?: { errorMessage?: string }[] | { message?: string };
}

// Why the last test or save failed, in the server's words.
function failureOf(error?: object | null) {
  const answer = (error as FailedRequest | undefined)?.responseJSON;

  return Array.isArray(answer)
    ? answer.map((failure) => failure.errorMessage).join(' ')
    : answer?.message;
}

// Why the last Test or Save failed, just above the footer and scrolled to, so it shows where the admin is looking
// instead of only at the top of a long form.
function ConnectionFailure({ error }: { error?: object | null }) {
  const ref = useRef<HTMLDivElement>(null);
  const failure = failureOf(error);

  useEffect(() => {
    ref.current?.scrollIntoView({ block: 'end' });
  }, [failure]);

  return failure ? (
    <div ref={ref}>
      <Alert kind={kinds.DANGER}>{failure}</Alert>
    </div>
  ) : null;
}

export default ConnectionFailure;
