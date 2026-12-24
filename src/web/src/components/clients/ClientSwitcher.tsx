"use client";

import { Building2 } from "lucide-react";
import { useLocale, useTranslations } from "next-intl";
import { clientName, ownClient } from "@/lib/clients";
import { useClients } from "./ClientsProvider";

/**
 * The client switcher (task T1): every client, the organisation's own records, or one client.
 * Every staff list follows it and new records are made for the client chosen; it is kept for this
 * browser session. Shown only to staff of an organisation that serves clients.
 */
export function ClientSwitcher({ className = "", testId = "client-switcher" }: { className?: string; testId?: string }) {
  const t = useTranslations("clients.switcher");
  const locale = useLocale();
  const { clients, choice, choose } = useClients();
  if (clients.length === 0) return null;
  return (
    <label className={`items-center gap-1.5 text-sm text-ink ${className}`} title={t("label")}>
      <Building2 aria-hidden="true" className="size-4 shrink-0 text-ink-muted" />
      <span className="sr-only">{t("label")}</span>
      <select value={choice ?? ""} onChange={(e) => choose(e.target.value || null)} data-testid={testId}
        className="min-h-8 w-full min-w-0 max-w-44 truncate rounded-control border border-line bg-surface px-2 py-1.5 font-semibold text-ink">
        <option value="">{t("all")}</option>
        <option value={ownClient}>{t("own")}</option>
        {clients.map((c) => <option key={c.id} value={c.id}>{clientName(c, locale)}</option>)}
      </select>
    </label>
  );
}

/** The chosen client's name, for the breadcrumbs; null while every client is shown. */
export function useChosenClientName(): string | null {
  const t = useTranslations("clients.switcher");
  const locale = useLocale();
  const { clients, choice } = useClients();
  if (choice === null) return null;
  if (choice === ownClient) return t("own");
  const client = clients.find((c) => c.id === choice);
  return client ? clientName(client, locale) : null;
}
