"use client";

import { ClientChip } from "@/components/clients/ClientChip";
import { useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";
import { ExportPdfButton } from "@/components/ExportPdfButton";
import { DataTable, filterControlClass, type Column } from "@/components/ui";
import { daysUntil, formatDay, type AssetSummary, type LabelLayout } from "@/lib/assets";
import { textIn } from "@/lib/cmdb";
import type { DateDisplayOptions } from "@/lib/format";
import type { Locale } from "@/lib/incidents";
import { AssetStateBadge } from "./common";

/** A warranty end with "Ends soon" or "Ended" when it does. */
export function WarrantyEnd({ endsOn, warningDays, display }: { endsOn: string | null; warningDays: number; display: DateDisplayOptions }) {
  const t = useTranslations("assets.list");
  if (!endsOn) return <>—</>;
  const days = daysUntil(endsOn);
  return (
    <>
      {formatDay(endsOn, display.locale, display.calendar, display.digits)}
      {days < 0 ? <span className="block text-xs font-semibold text-bad">{t("ended")}</span> : days <= warningDays ? <span className="block text-xs font-semibold text-warn">{t("endsSoon")}</span> : null}
    </>
  );
}

/**
 * The asset list (task G3) on the DataTable (task U2) with a checkbox per asset to print labels:
 * a PDF sheet of each tag as a QR code and Code 128 (small 3 × 8 or large 2 × 5 labels on A4),
 * made by the worker. Columns are chosen on the device; the asset list has no server-side sort.
 */
export function AssetTable({ items, csrfToken, display, warningDays }: { items: AssetSummary[]; csrfToken: string; display: DateDisplayOptions; warningDays: number }) {
  const t = useTranslations("assets.list");
  const locale = useLocale() as Locale;
  const [chosen, setChosen] = useState<string[]>([]);
  const [layout, setLayout] = useState<LabelLayout>("Small");
  const all = items.length > 0 && chosen.length === items.length;

  const columns: Column<AssetSummary>[] = [
    {
      key: "choose",
      header: <input type="checkbox" checked={all} aria-label={t("chooseAll")} className="size-5 accent-brand" onChange={(e) => setChosen(e.target.checked ? items.map((i) => i.id) : [])} />,
      cell: (a) => (
        <input type="checkbox" checked={chosen.includes(a.id)} aria-label={t("choose", { tag: a.tag })} className="size-5 accent-brand"
          onChange={(e) => setChosen((c) => (e.target.checked ? [...c, a.id] : c.filter((x) => x !== a.id)))} />
      ),
    },
    {
      key: "tag", header: t("tag"), label: t("tag"),
      cell: (a) => <span className="inline-flex flex-col items-start gap-1"><Link href={`/assets/${a.id}`} className="font-mono font-semibold text-brand underline-offset-4 hover:underline whitespace-nowrap" dir="ltr">{a.tag}</Link><ClientChip kind="configuration-item" id={a.id} /></span>,
    },
    {
      key: "name", header: t("name"), label: t("name"),
      cell: (a) => (
        <>
          <span dir="auto">{a.name}</span>
          <span className="block text-xs text-ink-muted">{textIn(a.class?.path, locale)}</span>
        </>
      ),
    },
    { key: "state", header: t("state"), label: t("state"), cell: (a) => <AssetStateBadge state={a.state} /> },
    { key: "assignedTo", header: t("assignedTo"), label: t("assignedTo"), hideOnPhone: true, cell: (a) => <span dir="auto">{a.assignedTo?.displayName ?? "—"}</span> },
    { key: "warranty", header: t("warranty"), label: t("warranty"), cell: (a) => <WarrantyEnd endsOn={a.warrantyEndsOn} warningDays={warningDays} display={display} /> },
  ];

  const toolbar = (
    <div className="flex flex-wrap items-center gap-3" role="group" aria-label={t("labels")}>
      <span>{t("chosen", { count: chosen.length })}</span>
      <label className="flex items-center gap-2">
        <span>{t("layout")}</span>
        <select value={layout} onChange={(e) => setLayout(e.target.value as LabelLayout)} className={filterControlClass}>
          <option value="Small">{t("layoutSmall")}</option>
          <option value="Large">{t("layoutLarge")}</option>
        </select>
      </label>
      {chosen.length > 0 ? (
        <ExportPdfButton path="/assets/labels" csrfToken={csrfToken} query={new URLSearchParams({ ids: chosen.join(","), layout }).toString()} />
      ) : (
        <span>{t("chooseForLabels")}</span>
      )}
    </div>
  );

  return (
    <div data-testid="asset-table">
      <DataTable id="assets" caption={t("title")} captionHidden columns={columns} rows={items} rowKey={(a) => a.id} rowTestId={(a) => `asset-row-${a.tag}`} toolbar={toolbar} />
    </div>
  );
}
