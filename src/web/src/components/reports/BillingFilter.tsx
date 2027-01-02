"use client";

import { useId } from "react";
import { useTranslations } from "next-intl";
import { fieldInput, primaryAction } from "@/components/forms/ui";
import { useClients } from "@/components/clients/ClientsProvider";
import { clientName } from "@/lib/clients";
import type { DigitSystem } from "@/lib/format";
import { monthName, monthStart } from "@/lib/time";

/** The client and month of a client service report (task T3): a plain GET form. */
export function BillingFilter({ client, month, months, chooseClient, display }: {
  client: string | null;
  month: string;
  months: string[];
  /** False for the client's own people. */
  chooseClient: boolean;
  display: { locale: string; digits: DigitSystem };
}) {
  const t = useTranslations("reports.billing");
  const tFilters = useTranslations("reports.filters");
  const { clients } = useClients();
  const id = useId();
  return (
    <form method="get" aria-label={tFilters("label")} className="flex flex-wrap items-end gap-3 rounded-card border border-line bg-surface p-(--space-card) shadow-card" data-testid="billing-filter">
      {chooseClient && (
        <div className="min-w-0 space-y-1">
          <label htmlFor={`${id}-client`} className="block text-sm font-semibold">{t("client")}</label>
          <select id={`${id}-client`} name="client" required defaultValue={client ?? ""} className={`${fieldInput} max-w-full`}>
            <option value="" disabled>{t("choose")}</option>
            {clients.map((c) => <option key={c.id} value={c.id}>{clientName(c, display.locale)}</option>)}
          </select>
        </div>
      )}
      <div className="space-y-1">
        <label htmlFor={`${id}-month`} className="block text-sm font-semibold">{t("month")}</label>
        <select id={`${id}-month`} name="from" defaultValue={monthStart(month)} className={fieldInput}>
          {months.map((m) => <option key={m} value={monthStart(m)}>{monthName(m, display.locale, display.digits)}</option>)}
        </select>
      </div>
      <button type="submit" className={primaryAction}>{tFilters("show")}</button>
    </form>
  );
}
