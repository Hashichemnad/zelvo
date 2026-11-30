import type { ReactNode } from "react";
import { ArrowDown, ArrowUp, ArrowUpDown } from "lucide-react";
import { Link } from "@/i18n/navigation";
import { ColumnChoice } from "./ColumnChoice";

export interface Column<Row> {
  key: string;
  header: ReactNode;
  cell: (row: Row) => ReactNode;
  /** Numbers and dates line up at the inline end. */
  align?: "start" | "end";
  /** Hidden on narrow screens (the row's first column still names it). */
  hideOnPhone?: boolean;
  /** The list's sort value (`number` sorts by `number` and `-number`); the header becomes a sort link. */
  sortKey?: string;
  /**
   * The column's name as plain text for the column chooser (task U2). Columns without one, and
   * the first column, are always shown.
   */
  label?: string;
}

export interface DataTableSort {
  /** The current sort value (`number`, `-number`), or undefined for the list's default order. */
  current: string | undefined;
  /** The address of the list sorted by `value` (filters and the rest of the query kept). */
  href: (value: string) => string;
  /** Read out with the header's link: "Sort by {column}". */
  label: (column: string) => string;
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
  /** Sortable headers for columns with a `sortKey` (server-side: each header is a link). */
  sort?: DataTableSort;
  /**
   * Turns on the column chooser (task U2): which columns are shown is kept on the device under
   * this name, for example `incidents`.
   */
  id?: string;
  /** A `data-testid` for each row. */
  rowTestId?: (row: Row) => string | undefined;
  /** Something before the table in its toolbar (count, bulk selection), beside the column chooser. */
  toolbar?: ReactNode;
}

/** The sort state of a column: ascending, descending or not sorted by it. */
export function sortState(current: string | undefined, key: string): "ascending" | "descending" | undefined {
  if (current === key) return "ascending";
  if (current === `-${key}`) return "descending";
  return undefined;
}

/**
 * A data table (UI-2): a caption, column headers with scope, the theme's row density
 * (`--space-row`), a sticky header, and its own sideways scrolling box so a narrow screen never
 * scrolls the page sideways (WCAG 1.4.10). Task U2 adds sortable headers (links, `aria-sort` on
 * the sorted column) and the column chooser; every cell carries `data-col` so a hidden column is
 * hidden by one style rule, whether the table was rendered on the server or in the browser.
 */
export function DataTable<Row>({ caption, captionHidden = false, columns, rows, rowKey, empty, sort, id, rowTestId, toolbar }: DataTableProps<Row>) {
  if (rows.length === 0 && empty) return <>{empty}</>;
  const align = (c: Column<Row>) => (c.align === "end" ? "text-end" : "text-start");
  const phone = (c: Column<Row>) => (c.hideOnPhone ? "hidden md:table-cell" : "");
  const header = (c: Column<Row>) => {
    if (!sort || !c.sortKey) return c.header;
    const state = sortState(sort.current, c.sortKey);
    // First choice ascending; the sorted column toggles.
    const next = state === "ascending" ? `-${c.sortKey}` : c.sortKey;
    const Icon = state === "ascending" ? ArrowUp : state === "descending" ? ArrowDown : ArrowUpDown;
    return (
      <Link href={sort.href(next)} scroll={false} className="inline-flex items-center gap-1 rounded hover:text-ink" data-testid={`sort-${c.key}`}>
        {c.header}
        <span className="sr-only">{sort.label(c.label ?? "")}</span>
        <Icon aria-hidden="true" className={`size-3.5 ${state ? "text-brand" : "opacity-60"}`} />
      </Link>
    );
  };

  const table = (
    <div className="overflow-x-auto rounded-card border border-line bg-surface shadow-card" data-testid="data-table">
      <table className="w-full border-collapse text-sm">
        <caption className={captionHidden ? "sr-only" : "px-(--space-card) py-3 text-start font-semibold text-ink"}>{caption}</caption>
        <thead className="sticky top-0 bg-surface-muted">
          <tr>
            {columns.map((c) => (
              <th key={c.key} scope="col" data-col={c.key} aria-sort={sort && c.sortKey ? sortState(sort.current, c.sortKey) ?? "none" : undefined}
                className={`border-b border-line px-3 py-2 font-semibold text-ink-muted ${align(c)} ${phone(c)}`}>
                {header(c)}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map((row) => (
            <tr key={rowKey(row)} data-testid={rowTestId?.(row)} className="border-b border-line last:border-b-0 hover:bg-surface-muted">
              {columns.map((c, i) => {
                const Cell = i === 0 ? "th" : "td";
                return (
                  <Cell key={c.key} data-col={c.key} scope={i === 0 ? "row" : undefined} className={`px-3 py-(--space-row) font-normal text-ink ${align(c)} ${phone(c)}`}>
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

  const choosable = columns.slice(1).filter((c) => c.label).map((c) => ({ key: c.key, label: c.label! }));
  if (!id && !toolbar) return table;
  return (
    <ColumnChoice table={id ?? null} columns={id ? choosable : []} toolbar={toolbar}>
      {table}
    </ColumnChoice>
  );
}
