"use client";

import { ClientChip } from "@/components/clients/ClientChip";
import { useState } from "react";
import { useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";
import { formatDateTime, type DateDisplayOptions } from "@/lib/format";
import { errorCodeOf, type Mailbox } from "@/lib/channels";
import type { GroupSummary, TreeNode } from "@/lib/directory";
import { cellClass, tableClass } from "../settings/integrations/ui";
import { MailboxForm } from "./MailboxForm";

/** Settings → Mailboxes: the organisation's mailboxes and a form to add one (task E2). */
export function MailboxesPanel({
  initial,
  csrfToken,
  categories,
  groups,
  display,
}: {
  initial: Mailbox[];
  csrfToken: string;
  categories: TreeNode[];
  groups: GroupSummary[];
  display: DateDisplayOptions;
}) {
  const t = useTranslations("channels.mailboxes");
  const [mailboxes, setMailboxes] = useState(initial);
  const [adding, setAdding] = useState(false);

  return (
    <div className="space-y-6" data-testid="mailboxes-panel">
      <p className="max-w-3xl">{t("intro")}</p>
      {mailboxes.length === 0 ? (
        <p>{t("empty")}</p>
      ) : (
        <div className="overflow-x-auto rounded-card border border-line bg-surface shadow-card">
          <table className={tableClass}>
            <caption className="sr-only">{t("title")}</caption>
            <thead>
              <tr>
                <th scope="col" className={cellClass}>{t("fields.name")}</th>
                <th scope="col" className={cellClass}>{t("fields.address")}</th>
                <th scope="col" className={cellClass}>{t("fields.provider")}</th>
                <th scope="col" className={cellClass}>{t("lastRead")}</th>
              </tr>
            </thead>
            <tbody>
              {mailboxes.map((m) => {
                const code = errorCodeOf(m.lastError);
                return (
                  <tr key={m.id} data-testid="mailbox-row">
                    <td className={cellClass}>
                      <Link href={`/settings/mailboxes/${m.id}`} className="font-semibold text-brand underline">{m.name}</Link>
<ClientChip kind="mailbox" id={m.id} />
                      {m.status === "Disabled" && <span className="block text-sm text-ink-muted">{t("statuses.Disabled")}</span>}
                    </td>
                    <td className={cellClass}><span dir="ltr">{m.address}</span></td>
                    <td className={cellClass}>{t(`providers.${m.provider}`)}</td>
                    <td className={cellClass}>
                      {m.lastCheckedAt ? formatDateTime(new Date(m.lastCheckedAt), display) : t("never")}
                      {m.lastCheckSucceeded === false && <span className="block text-bad">{t.has(`errors.${code}`) ? t(`errors.${code}`) : t("errors.other")}</span>}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}
      {adding ? (
        <section className="space-y-3 rounded-card border border-line p-(--space-card) bg-surface shadow-card" aria-label={t("addTitle")}>
          <h2 className="text-lg font-semibold">{t("addTitle")}</h2>
          <MailboxForm mailbox={null} csrfToken={csrfToken} categories={categories} groups={groups} onSaved={(saved) => { setMailboxes([...mailboxes, saved]); setAdding(false); }} />
        </section>
      ) : (
        <button type="button" className="rounded-control bg-brand px-4 py-2 font-semibold text-on-brand focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand" onClick={() => setAdding(true)}>{t("addTitle")}</button>
      )}
    </div>
  );
}
