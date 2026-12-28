import React, { useCallback } from 'react';
import { useSelect } from 'App/SelectContext';
import TableSelectCell from 'Components/Table/Cells/TableSelectCell';
import VirtualTableSelectCell from 'Components/Table/Cells/VirtualTableSelectCell';

interface SelectCellProps {
  id: number;
  isDisabled?: boolean;
}

interface SelectedChange {
  id: number;
  value: boolean | null;
  shiftKey?: boolean;
}

// Whether the row is picked, and what ticking its box does, kept in the page's SelectProvider, as Sonarr main's
// SeriesIndexRow does it.
export function useRowSelect(id: number) {
  const [selectState, selectDispatch] = useSelect();
  const onSelectedChange = useCallback(
    ({ value, shiftKey = false }: SelectedChange) => {
      selectDispatch({
        type: 'toggleSelected',
        id,
        isSelected: !!value,
        shiftKey,
      });
    },
    [id, selectDispatch]
  );

  return { isSelected: !!selectState.selectedState[id], onSelectedChange };
}

// A row's box in select mode, in a table. One that can't be ticked stays unticked when all are.
function SelectCell({ id, isDisabled = false }: SelectCellProps) {
  const { isSelected, onSelectedChange } = useRowSelect(id);

  return (
    <TableSelectCell
      id={id}
      isDisabled={isDisabled}
      isSelected={isSelected && !isDisabled}
      onSelectedChange={onSelectedChange}
    />
  );
}

// A row's box in select mode, in a table that draws only the rows on screen.
export function VirtualSelectCell({ id }: SelectCellProps) {
  return (
    <VirtualTableSelectCell id={id} isDisabled={false} {...useRowSelect(id)} />
  );
}

export default SelectCell;
