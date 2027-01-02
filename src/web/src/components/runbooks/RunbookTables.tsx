import { getTranslations } from "next-intl/server";
import { ClientChip } from "@/components/clients/ClientChip";
import { Localized } from "@/components/directory/common";
import { DataTable, type Column } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { formatDateTime, type DateDisplayOptions } from "@/lib/format";
import type { HistoryEntry, Locale } from "@/lib/incidents";
import type { RunSummary } from "@/lib/runbooks";
import { RiskBadge, RunStatusBadge } from "./common";

const link = "font-semibold text-brand underline-offset-4 hover:underline";

/** Runs of runbooks on the list pattern (module 29). */
export async function RunTable({ runs, display, withRunbook = true }: { runs: RunSummary[]; display: DateDisplayOptions; withRunbook?: boolean }) {
  const t = await getTranslations({ locale: display.locale, namespace: "runbooks" });
  const locale = display.locale as Locale;
  const columns: Column<RunSummary>[] = [
    { key: "number", header: t("run"), cell: (r) => <Link href={`/runbooks/runs/${r.id}`} className={link}><bdi dir="ltr" className="whitespace-nowrap">{r.number}</bdi></Link> },
    ...(withRunbook ? [{ key: "runbook", header: t("runbook"), label: t("runbook"), cell: (r: RunSummary) => <Link href={`/runbooks/${r.runbook.id}`} className={link}><Localized text={r.runbook.name} locale={locale} /></Link> }] : []),
    { key: "status", header: t("status"), label: t("status"), cell: (r) => <RunStatusBadge status={r.status} dryRun={r.dryRun} /> },
    { key: "risk", header: t("riskLevel"), label: t("riskLevel"), hideOnPhone: true, cell: (r) => (r.risk ? <RiskBadge risk={r.risk} /> : "—") },
    {
      key: "for", header: t("for"), label: t("for"),
      cell: (r) => (
        <span className="flex flex-col items-start gap-1 [&>a]:inline-block [&>a]:min-h-[24px]">
          {r.ticket && <Link href={`/incidents/${r.ticket.id}`} className={link}><bdi dir="ltr" className="whitespace-nowrap">{r.ticket.number}</bdi></Link>}
          {r.alertGroup && <Link href={`/events?group=${r.alertGroup.id}`} className={link}><bdi>{r.alertGroup.title}</bdi></Link>}
          {r.configurationItem && <Link href={`/cmdb/${r.configurationItem.id}`} className={link}><bdi>{r.configurationItem.name}</bdi></Link>}
          {!r.ticket && !r.alertGroup && !r.configurationItem && "—"}
          {r.ticket ? <ClientChip kind="ticket" id={r.ticket.id} /> : r.alertGroup ? <ClientChip kind="alert-group" id={r.alertGroup.id} />
            : r.configurationItem && <ClientChip kind="configuration-item" id={r.configurationItem.id} />}
        </span>
      ),
    },
    { key: "by", header: t("by"), label: t("by"), hideOnPhone: true, cell: (r) => (r.requestedBy ? <bdi>{r.requestedBy.displayName}</bdi> : t(`triggers.${r.trigger}`)) },
    { key: "started", header: t("started"), label: t("started"), align: "end", cell: (r) => formatDateTime(new Date(r.createdAt), display) },
  ];
  return <DataTable id="runbook-runs" caption={t("runs")} captionHidden columns={columns} rows={runs} rowKey={(r) => r.id} rowTestId={() => "runbook-run-row"} empty={<p className="text-ink-muted">{t("noRuns")}</p>} />;
}

/** A runbook's history from the audit log. */
export async function RunbookHistory({ entries, display }: { entries: HistoryEntry[]; display: DateDisplayOptions }) {
  const t = await getTranslations({ locale: display.locale, namespace: "runbooks" });
  if (entries.length === 0) return <p className="text-ink-muted">{t("noHistory")}</p>;
  return (
    <ol className="space-y-2" data-testid="runbook-history">
      {entries.map((entry) => {
        const key = entry.action.replaceAll(".", "_");
        const details = entry.details ?? {};
        const about = (details.run ?? details.version) as string | number | undefined;
        return (
          <li key={entry.sequence} className="flex flex-wrap gap-x-2 border-s-2 border-line ps-3">
            <span className="font-semibold">{t.has(`history.${key}`) ? t(`history.${key}`) : t("history.changed")}</span>
            {about !== undefined && <bdi dir="ltr">{typeof about === "number" ? t("version", { number: about }) : about}</bdi>}
            <span className="text-sm text-ink-muted"><bdi>{entry.actorName ?? t("system")}</bdi> · {formatDateTime(new Date(entry.occurredAt), display)}</span>
          </li>
        );
      })}
    </ol>
  );
}
