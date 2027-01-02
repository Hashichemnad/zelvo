"use client";

import { useId, useState } from "react";
import { useTranslations } from "next-intl";
import { useClients } from "@/components/clients/ClientsProvider";
import { fieldInput, primaryAction } from "@/components/forms/ui";
import { clientName } from "@/lib/clients";
import type { Quarter } from "@/lib/evidence";
import { formatDay, formatFigure, type ReportDisplay } from "@/lib/reports";

/** The quarter and client of the evidence report (task Q2): a plain GET form. Other dates, from an email's link, stay a choice. */
export function EvidenceFilter({ from, to, client, quarters, display }: {
  from: string;
  to: string;
  client: string;
  quarters: Quarter[];
  display: ReportDisplay;
}) {
  const t = useTranslations("reports.evidence");
  const tFilters = useTranslations("reports.filters");
  const tSchedules = useTranslations("reports.schedules");
  const { clients } = useClients();
  const id = useId();
  const other = !quarters.some((q) => q.from === from && q.to === to);
  const [chosen, setChosen] = useState(`${from}/${to}`);
  const [start, end] = chosen.split("/");
  // Years without grouping.
  const year = (value: number) => new Intl.NumberFormat(display.locale, { numberingSystem: display.digits, useGrouping: false }).format(value);
  return (
    <form method="get" aria-label={tFilters("label")} className="flex flex-wrap items-end gap-3 rounded-card border border-line bg-surface p-(--space-card) shadow-card" data-testid="evidence-filter">
      <input type="hidden" name="from" value={start} />
      <input type="hidden" name="to" value={end} />
      <div className="min-w-0 space-y-1">
        <label htmlFor={`${id}-quarter`} className="block text-sm font-semibold">{t("quarter")}</label>
        <select id={`${id}-quarter`} value={chosen} onChange={(e) => setChosen(e.target.value)} className={`${fieldInput} max-w-full`}>
          {other && <option value={`${from}/${to}`}>{t("custom")}: {formatDay(from, display)} – {formatDay(to, display)}</option>}
          {quarters.map((q) => (
            <option key={q.from} value={`${q.from}/${q.to}`}>{t("quarterName", { quarter: formatFigure(q.quarter, display), year: year(q.year) })}</option>
          ))}
        </select>
      </div>
      {clients.length > 0 && (
        <div className="min-w-0 space-y-1">
          <label htmlFor={`${id}-client`} className="block text-sm font-semibold">{tSchedules("client")}</label>
          <select id={`${id}-client`} name="client" defaultValue={client || "all"} className={`${fieldInput} max-w-full`}>
            <option value="all">{tSchedules("everyClient")}</option>
            {clients.map((c) => <option key={c.id} value={c.id}>{clientName(c, display.locale)}</option>)}
          </select>
        </div>
      )}
      <button type="submit" className={primaryAction}>{tFilters("show")}</button>
    </form>
  );
}
