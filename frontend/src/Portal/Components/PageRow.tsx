import React, { ReactNode } from 'react';
import TableRowButton from 'Components/Table/TableRowButton';
import useRowPress from './useRowPress';

interface PageRowProps {
  page: string;
  children: ReactNode;
}

// A table row that opens a page wherever it's pressed, as a row of Sonarr's Events log opens its details.
function PageRow({ page, children }: PageRowProps) {
  return (
    <TableRowButton onPress={useRowPress(page)}>{children}</TableRowButton>
  );
}

export default PageRow;
