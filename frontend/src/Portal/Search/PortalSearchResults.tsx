import classNames from 'classnames';
import React from 'react';
import Link from 'Components/Link/Link';
import translate from 'Utilities/String/translate';
import Person from '../Components/Person';
import RequestPoster from '../Requests/RequestPoster';
import { SearchItem } from './usePortalSearch';
import styles from './PortalSearch.css';

// A member with their picture and @handle, or a title with its poster.
function ResultLabel({ item }: { item: SearchItem }) {
  if (item.person) {
    return (
      <span className={styles.label}>
        <Person
          name={item.label}
          handle={item.person.handle}
          avatar={item.person.avatar}
          handleClassName={styles.handle}
        />
      </span>
    );
  }

  return (
    <>
      <RequestPoster url={item.poster} className={styles.poster} />
      <span className={styles.label} title={item.label}>
        {item.label}
      </span>
    </>
  );
}

interface ResultProps {
  item: SearchItem;
  isHighlighted: boolean;
  onOpen: () => void;
}

// A request also shows who asked for it, a library title where it is.
function Result({ item, isHighlighted, onOpen }: ResultProps) {
  return (
    <Link
      className={classNames(styles.result, isHighlighted && styles.highlighted)}
      to={item.path}
      onPress={onOpen}
    >
      <ResultLabel item={item} />
      {item.requester && (
        <span className={styles.detail}>
          <Person
            name={item.requester.name ?? translate('PortalUnknownMember')}
            avatar={item.requester.avatar}
            size="small"
          />
        </span>
      )}
      {item.detail && <span className={styles.detail}>{item.detail}</span>}
    </Link>
  );
}

interface PortalSearchResultsProps {
  items: SearchItem[];
  highlight: number;
  onOpen: () => void;
}

// A press on a result leaves the focus in the box, so the list stays until the press ends, however long it's held.
function keepFocus(event: React.MouseEvent) {
  event.preventDefault();
}

// The results under the header search, grouped by kind, each opening its page; Enter opens the highlighted one.
function PortalSearchResults({
  items,
  highlight,
  onOpen,
}: PortalSearchResultsProps) {
  return (
    <div className={styles.results} onMouseDown={keepFocus}>
      {!items.length && (
        <div className={styles.nothing}>{translate('PortalNothingFound')}</div>
      )}

      {items.map((item, index) => (
        <React.Fragment key={item.path}>
          {(index === 0 || items[index - 1].group !== item.group) && (
            <div className={styles.group}>{item.group}</div>
          )}
          <Result
            item={item}
            isHighlighted={index === highlight}
            onOpen={onOpen}
          />
        </React.Fragment>
      ))}
    </div>
  );
}

export default PortalSearchResults;
