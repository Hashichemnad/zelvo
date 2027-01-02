"use client";

import { useSearchParams } from "next/navigation";
import { useId } from "react";
import { useLocale, useTranslations } from "next-intl";
import { clientName } from "@/lib/clients";
import { buttonClass } from "@/components/ui/Button";
import { controlClass } from "@/components/ui/Button.classes";
import { useClients } from "./ClientsProvider";

/**
 * Whose settings a page shows (task T2): the organisation's, or those of one client on the pages
 * where a client may have its own (branding, notification wording, privacy notice). Nothing for
 * organisations without clients.
 */
export function ClientSettingsPicker() {
  const t = useTranslations("clients.settingsOf");
  const locale = useLocale();
  const id = useId();
  const { clients } = useClients();
  const chosen = useSearchParams()?.get("client") ?? "";
  if (clients.length === 0) return null;
  return (
    <form method="get" className="flex flex-wrap items-end gap-2 rounded-card border border-line bg-surface p-(--space-card) shadow-card" data-testid="client-settings-picker">
      <div className="space-y-1">
        <label htmlFor={`${id}-client`} className="block font-semibold">{t("label")}</label>
        <select id={`${id}-client`} key={chosen} name="client" defaultValue={chosen} className={`${controlClass} max-w-full`} aria-describedby={`${id}-help`}>
          <option value="">{t("own")}</option>
          {clients.map((c) => <option key={c.id} value={c.id}>{clientName(c, locale)}</option>)}
        </select>
      </div>
      <button type="submit" className={buttonClass("secondary")}>{t("show")}</button>
      <p id={`${id}-help`} className="basis-full text-sm text-ink-muted">{t("help")}</p>
    </form>
  );
}
