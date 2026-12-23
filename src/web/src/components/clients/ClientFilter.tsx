"use client";

import { useSearchParams } from "next/navigation";
import { useLocale, useTranslations } from "next-intl";
import { allClients, clientName, ownClient } from "@/lib/clients";
import { controlClass } from "@/components/ui/Button.classes";
import { useClients } from "./ClientsProvider";

/** The client filter of every staff list's filter panel (task T1); it wins over the switcher for this list. */
export function ClientFilter() {
  const t = useTranslations("clients.switcher");
  const locale = useLocale();
  const { clients, choice } = useClients();
  const chosen = useSearchParams()?.get("client") ?? null;
  if (clients.length === 0) return null;
  return (
    <label className="space-y-1 text-sm">
      <span className="block font-semibold text-ink">{t("client")}</span>
      <select key={`${chosen}:${choice}`} name="client" defaultValue={chosen ?? choice ?? allClients} className={`${controlClass} max-w-[16rem]`} data-testid="client-filter">
        <option value={allClients}>{t("all")}</option>
        <option value={ownClient}>{t("own")}</option>
        {clients.map((c) => <option key={c.id} value={c.id}>{clientName(c, locale)}</option>)}
      </select>
    </label>
  );
}
