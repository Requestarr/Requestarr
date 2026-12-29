import React, { useCallback, useState } from 'react';
import Label from 'Components/Label';
import Link from 'Components/Link/Link';
import RelativeDateCell from 'Components/Table/Cells/RelativeDateCell';
import TableRowCell from 'Components/Table/Cells/TableRowCell';
import Column from 'Components/Table/Column';
import TableRowButton from 'Components/Table/TableRowButton';
import { visibleCells } from '../Components/PortalList';
import { useRowOpen } from '../Components/useRowPress';
import { libraryPath } from '../Library/libraryText';
import { titleTypeText } from '../portalText';
import { PortalMediaServerProblem } from '../PortalTypes';
import { PortalAction } from '../usePortalAction';
import { FixButton, IgnoreButton } from './ProblemButtons';
import ProblemDetailsModal from './ProblemDetailsModal';
import styles from '../Portal.css';

interface ProblemRowProps {
  problem: PortalMediaServerProblem;
  columns: Column[];
  server: string;
  action: PortalAction;
}

// A quieter line under what a cell says.
function Muted({ text }: { text: string | null }) {
  return text ? <div className={styles.muted}>{text}</div> : null;
}

// Something wrong on the media server. Pressing it opens its details, as a row of Sonarr's Events log does; its title
// opens the title's own page.
function ProblemRow({ problem, columns, server, action }: ProblemRowProps) {
  const [isOpen, setIsOpen] = useState(false);
  const onOpen = useCallback(() => setIsOpen(true), []);
  const onClose = useCallback(() => setIsOpen(false), []);
  const onRowPress = useRowOpen(onOpen);

  return (
    <>
      <TableRowButton onPress={onRowPress}>
        {visibleCells(columns, {
          contentType: (
            <TableRowCell>
              <Label>{titleTypeText(problem.contentType)}</Label>
            </TableRowCell>
          ),
          title: (
            <TableRowCell>
              {problem.library ? (
                <Link to={libraryPath(problem.library)}>{problem.title}</Link>
              ) : (
                <Link onPress={onOpen}>{problem.title}</Link>
              )}
            </TableRowCell>
          ),
          problem: (
            <TableRowCell>
              {problem.problem}
              <Muted text={problem.says} />
              <Muted text={problem.askedBy} />
            </TableRowCell>
          ),
          plan: (
            <TableRowCell>
              {problem.plan}
              <Muted text={problem.reason ?? problem.why} />
            </TableRowCell>
          ),
          found: (
            <RelativeDateCell className={styles.narrow} date={problem.found} />
          ),
          actions: (
            <TableRowCell className={styles.narrow}>
              <div className={styles.rowActions}>
                {!problem.isIgnored && (
                  <FixButton problem={problem} action={action} />
                )}
                <IgnoreButton problem={problem} action={action} />
              </div>
            </TableRowCell>
          ),
        })}
      </TableRowButton>

      <ProblemDetailsModal
        problem={problem}
        server={server}
        isOpen={isOpen}
        action={action}
        onModalClose={onClose}
      />
    </>
  );
}

export default ProblemRow;
