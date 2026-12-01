"use client";

import * as Menu from "@radix-ui/react-dropdown-menu";
import { Check, Columns3 } from "lucide-react";
import { useEffect, useState, type ReactNode } from "react";
import { useTranslations } from "next-intl";
import { hiddenColumns, onShellStorage, setHiddenColumns } from "@/lib/shell-storage";
import { buttonClass } from "./Button";

const itemClass =
  "flex cursor-pointer select-none items-center gap-2 rounded-control px-3 py-2 text-sm text-ink outline-none data-[highlighted]:bg-brand-soft data-[highlighted]:text-brand";

/** Keys may only be letters, digits, `-` and `_`, so they are safe inside a style rule. */
const safeKey = (key: string) => /^[a-zA-Z0-9_-]{1,40}$/.test(key);

/**
 * The toolbar of a data table and its column chooser (task U2): a menu of the table's columns
 * with a tick for each one shown; the choice is kept on the device (never sent anywhere). Hidden
 * columns are hidden by a style rule on their `data-col` cells, so the table itself can be
 * rendered on the server. Before the browser has read the stored choice every column shows.
 */
export function ColumnChoice({ table, columns, toolbar, children }: {
  /** The table's name for the stored choice; null for a toolbar without a chooser. */
  table: string | null;
  columns: { key: string; label: string }[];
  toolbar?: ReactNode;
  children: ReactNode;
}) {
  const t = useTranslations("ui.table");
  const [hidden, setHidden] = useState<string[]>([]);

  useEffect(() => {
    if (!table) return;
    const load = () => setHidden(hiddenColumns(table));
    load();
    return onShellStorage(load);
  }, [table]);

  const shownKeys = columns.map((c) => c.key);
  const active = hidden.filter((k) => shownKeys.includes(k) && safeKey(k));
  const toggle = (key: string) => {
    if (!table) return;
    const next = active.includes(key) ? active.filter((k) => k !== key) : [...active, key];
    setHidden(next);
    setHiddenColumns(table, next);
  };
  const scope = table && safeKey(table) ? table : "table";
  const rule = active.map((k) => `[data-table="${scope}"] [data-col="${k}"]{display:none}`).join("");

  return (
    <div className="space-y-2" data-table={scope}>
      {rule && <style>{rule}</style>}
      {(toolbar || (table && columns.length > 0)) && (
        <div className="flex flex-wrap items-center justify-between gap-2">
          <div className="flex min-w-0 flex-wrap items-center gap-2 text-sm text-ink-muted">{toolbar}</div>
          {table && columns.length > 0 && (
            <Menu.Root>
              <Menu.Trigger className={buttonClass("secondary", "sm")} data-testid="column-choice">
                <Columns3 aria-hidden="true" className="size-4" />
                {t("columns")}
                {active.length > 0 && <span className="text-ink-muted">({t("hiddenCount", { count: active.length })})</span>}
              </Menu.Trigger>
              <Menu.Portal>
                <Menu.Content align="end" sideOffset={4} className="z-50 min-w-48 rounded-card border border-line bg-surface p-1 shadow-card">
                  <Menu.Label className="px-3 py-1.5 text-xs font-semibold text-ink-muted">{t("columnsShown")}</Menu.Label>
                  {columns.map((c) => (
                    <Menu.CheckboxItem key={c.key} checked={!active.includes(c.key)} onSelect={(e) => { e.preventDefault(); toggle(c.key); }}
                      className={itemClass} data-testid={`column-${c.key}`}>
                      <span className="grid size-4 place-items-center">
                        <Menu.ItemIndicator><Check aria-hidden="true" className="size-4" /></Menu.ItemIndicator>
                      </span>
                      {c.label}
                    </Menu.CheckboxItem>
                  ))}
                  {active.length > 0 && (
                    <>
                      <Menu.Separator className="my-1 h-px bg-line" />
                      <Menu.Item className={itemClass} onSelect={() => { setHidden([]); if (table) setHiddenColumns(table, []); }}>
                        <span className="size-4" />
                        {t("showAll")}
                      </Menu.Item>
                    </>
                  )}
                </Menu.Content>
              </Menu.Portal>
            </Menu.Root>
          )}
        </div>
      )}
      {children}
    </div>
  );
}
