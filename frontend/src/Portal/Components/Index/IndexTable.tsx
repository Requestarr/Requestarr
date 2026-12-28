import React, {
  CSSProperties,
  ReactNode,
  RefObject,
  useCallback,
  useRef,
} from 'react';
import { FixedSizeList as List, ListChildComponentProps } from 'react-window';
import Link from 'Components/Link/Link';
import Scroller from 'Components/Scroller/Scroller';
import Column from 'Components/Table/Column';
import ScrollDirection from 'Helpers/Props/ScrollDirection';
import { useRowSelect } from '../Select/SelectCell';
import useRowPress from '../useRowPress';
import IndexTableHeader from './IndexTableHeader';
import useIndexScroll from './useIndexScroll';
import useJumpToCharacter from './useJumpToCharacter';
import styles from './IndexTable.css';

// The approximate height of the header and padding, added when jumping below the first row, as Sonarr's table.
const JUMP_OFFSET = 57;

interface PressableRowProps {
  id: number;
  page: string;
  isSelectMode: boolean;
  style: CSSProperties;
  children: ReactNode;
}

// A row that opens its item's page wherever it's pressed; in select mode it ticks the row's box instead, so a press
// beside the box doesn't leave the page and lose what's picked.
function PressableRow(props: PressableRowProps) {
  const { id, page, isSelectMode, style, children } = props;
  const { isSelected, onSelectedChange } = useRowSelect(id);
  const onPick = useCallback(
    (shiftKey: boolean) =>
      onSelectedChange({ id, value: !isSelected, shiftKey }),
    [id, isSelected, onSelectedChange]
  );

  return (
    <Link
      component="div"
      className={isSelectMode ? styles.picking : styles.row}
      style={{ display: 'flex', justifyContent: 'space-between', ...style }}
      onPress={useRowPress(page, isSelectMode ? onPick : undefined)}
    >
      {children}
    </Link>
  );
}

interface RowItemData<T> {
  items: T[];
  isSelectMode: boolean;
  pageOf: (item: T) => string;
  renderRow: (item: T) => ReactNode;
}

function Row<T extends { id: number }>({
  index,
  style,
  data,
}: ListChildComponentProps<RowItemData<T>>) {
  if (index >= data.items.length) {
    return null;
  }

  const item = data.items[index];

  return (
    <PressableRow
      id={item.id}
      page={data.pageOf(item)}
      isSelectMode={data.isSelectMode}
      style={style}
    >
      {data.renderRow(item)}
    </PressableRow>
  );
}

interface IndexTableProps<T> {
  items: T[];
  columns: Column[];

  // Each column's width, by its name, for the header (its cells take the same).
  columnStyles: Record<string, string>;

  // Each item's title or name, for the jump bar.
  texts: string[];
  rowHeight: number;
  sortKey?: string;
  sortDirection?: string;
  jumpToCharacter?: string;
  scrollerRef: RefObject<HTMLElement>;
  isSelectMode: boolean;
  isSmallScreen: boolean;
  onSortPress: (sortKey: string) => void;

  // The row's cells: its box in select mode, then a cell for each column shown.
  renderRow: (item: T) => ReactNode;

  // The page pressing the row opens.
  pageOf: (item: T) => string;
}

// A list in a table that draws only the rows on screen, as Sonarr main's Series/Index/Table/SeriesIndexTable lists the
// series and Prowlarr's IndexerIndexTable the indexers: the header, then a row for each item.
function IndexTable<T extends { id: number }>(props: IndexTableProps<T>) {
  const { items, rowHeight, scrollerRef, isSmallScreen } = props;
  const listRef = useRef<List<RowItemData<T>>>(null);
  const onScrollTop = useCallback(
    (scrollTop: number) => listRef.current?.scrollTo(scrollTop),
    []
  );
  const { measureRef, size } = useIndexScroll(
    scrollerRef,
    isSmallScreen,
    onScrollTop
  );
  const scrollTopOf = useCallback(
    (index: number) => (index > 0 ? index * rowHeight + JUMP_OFFSET : 0),
    [rowHeight]
  );

  useJumpToCharacter({
    texts: props.texts,
    jumpToCharacter: props.jumpToCharacter,
    scrollerRef,
    scrollTopOf,
    onScrollTop,
  });

  return (
    <div ref={measureRef}>
      <Scroller
        className={styles.tableScroller}
        scrollDirection={ScrollDirection.Horizontal}
      >
        <IndexTableHeader
          columns={props.columns}
          columnStyles={props.columnStyles}
          sortKey={props.sortKey}
          sortDirection={props.sortDirection}
          isSelectMode={props.isSelectMode}
          onSortPress={props.onSortPress}
        />
        <List<RowItemData<T>>
          ref={listRef}
          style={{ width: '100%', height: '100%', overflow: 'none' }}
          width={size.width}
          height={size.height}
          itemCount={items.length}
          itemSize={rowHeight}
          itemData={{
            items,
            isSelectMode: props.isSelectMode,
            pageOf: props.pageOf,
            renderRow: props.renderRow,
          }}
        >
          {Row}
        </List>
      </Scroller>
    </div>
  );
}

export default IndexTable;
