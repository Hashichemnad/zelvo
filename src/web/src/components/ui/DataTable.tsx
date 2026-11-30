import type { ReactNode } from "react";

export interface Column<Row> {
  key: string;
  header: ReactNode;
  cell: (row: Row) => ReactNode;
  /** Numbers and dates line up at the inline end. */
  align?: "start" | "end";
  /** Hidden on narrow screens (the row's first column still names it). */
  hideOnPhone?: boolean;
}

export interface DataTableProps<Row> {
  /** The table's name (caption), read out by screen readers; visible unless `captionHidden`. */
  caption: ReactNode;
  captionHidden?: boolean;
  columns: Column<Row>[];
  rows: Row[];
  rowKey: (row: Row) => string;
  /** Shown instead of the table when there are no rows. */
  empty?: ReactNode;
}

/**
 * A data table (UI-2): a caption, column headers with scope, the theme's row density
 * (`--space-row`), a sticky header, and its own sideways scrolling box so a narrow screen never
 * scrolls the page sideways (WCAG 1.4.10).
 */
export function DataTable<Row>({ caption, captionHidden = false, columns, rows, rowKey, empty }: DataTableProps<Row>) {
  if (rows.length === 0 && empty) return <>{empty}</>;
  const align = (c: Column<Row>) => (c.align === "end" ? "text-end" : "text-start");
  const phone = (c: Column<Row>) => (c.hideOnPhone ? "hidden md:table-cell" : "");
  return (
    <div className="overflow-x-auto rounded-card border border-line bg-surface shadow-card" data-testid="data-table">
      <table className="w-full border-collapse text-sm">
        <caption className={captionHidden ? "sr-only" : "px-(--space-card) py-3 text-start font-semibold text-ink"}>{caption}</caption>
        <thead className="sticky top-0 bg-surface-muted">
          <tr>
            {columns.map((c) => (
              <th key={c.key} scope="col" className={`border-b border-line px-3 py-2 font-semibold text-ink-muted ${align(c)} ${phone(c)}`}>{c.header}</th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map((row) => (
            <tr key={rowKey(row)} className="border-b border-line last:border-b-0 hover:bg-surface-muted">
              {columns.map((c, i) => {
                const Cell = i === 0 ? "th" : "td";
                return (
                  <Cell key={c.key} scope={i === 0 ? "row" : undefined} className={`px-3 py-(--space-row) font-normal text-ink ${align(c)} ${phone(c)}`}>
                    {c.cell(row)}
                  </Cell>
                );
              })}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
