import { ClientChip } from "@/components/clients/ClientChip";
import { useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";
import { formatDateTime, type DateDisplayOptions } from "@/lib/format";
import { inLanguage, levelName, type Incident, type IncidentSettings, type Locale } from "@/lib/incidents";
import { listHref, type ListQuery } from "@/lib/list-query";
import { SlaCell } from "@/components/sla/SlaClocks";
import { Badge, DataTable, type Column } from "@/components/ui";
import { MajorBadge, StateBadge } from "./StateBadge";

/** A priority as a badge: P1 and P2 marked as urgent, the name always in words. */
export function PriorityBadge({ priority, settings, locale }: { priority: number | undefined; settings: IncidentSettings | null; locale: Locale }) {
  if (priority === undefined) return <span className="text-ink-muted">—</span>;
  const name = levelName(settings?.priorityMatrix.priorities ?? [], priority, locale);
  return <Badge tone={priority <= 2 ? "bad" : priority === 3 ? "warn" : "neutral"}>{name}</Badge>;
}

/**
 * The staff incident list on the DataTable (task U2): sortable number, title, priority and last
 * update; columns chosen on the device; the SLA as the most urgent clock.
 */
export function StaffIncidentTable({ incidents, settings, display, query, basePath = "/incidents" }: {
  incidents: Incident[];
  settings: IncidentSettings | null;
  display: DateDisplayOptions;
  query: ListQuery;
  basePath?: string;
}) {
  const t = useTranslations("incidents");
  const tTable = useTranslations("ui.table");
  const locale = display.locale as Locale;
  const columns: Column<Incident>[] = [
    {
      key: "number", header: t("columns.number"), label: t("columns.number"), sortKey: "number",
      cell: (i) => <span className="inline-flex flex-col items-start gap-1"><Link href={`${basePath}/${i.id}`} className="font-mono font-semibold text-brand underline-offset-4 hover:underline whitespace-nowrap" dir="ltr">{i.number}</Link><ClientChip kind="ticket" id={i.id} /></span>,
    },
    { key: "title", header: t("columns.title"), label: t("columns.title"), sortKey: "title", cell: (i) => <span className="inline-flex flex-wrap items-center gap-2"><span dir="auto">{i.title}</span>{i.isMajor && <MajorBadge />}</span> },
    { key: "state", header: t("columns.state"), label: t("columns.state"), cell: (i) => <StateBadge state={i.state} /> },
    { key: "priority", header: t("columns.priority"), label: t("columns.priority"), sortKey: "priority", cell: (i) => <PriorityBadge priority={i.priority} settings={settings} locale={locale} /> },
    { key: "group", header: t("fields.group"), label: t("fields.group"), hideOnPhone: true, cell: (i) => (i.group ? <span dir="auto">{inLanguage(i.group.name, locale).value}</span> : <span className="text-ink-muted">—</span>) },
    { key: "requester", header: t("columns.requester"), label: t("columns.requester"), hideOnPhone: true, cell: (i) => i.requester?.displayName ?? "—" },
    { key: "assignee", header: t("columns.assignee"), label: t("columns.assignee"), cell: (i) => i.assignee?.displayName ?? <span className="text-ink-muted">{t("fields.unassigned")}</span> },
    { key: "sla", header: t("columns.sla"), label: t("columns.sla"), cell: (i) => <SlaCell clocks={i.sla} display={display} /> },
    { key: "updated", header: t("columns.updated"), label: t("columns.updated"), sortKey: "updated", align: "end", cell: (i) => formatDateTime(new Date(i.updatedAt), display) },
  ];
  return (
    <DataTable
      id="incidents"
      caption={t("title")}
      captionHidden
      columns={columns}
      rows={incidents}
      rowKey={(i) => i.id}
      rowTestId={(i) => `incident-row-${i.number}`}
      sort={{ current: query.sort, href: (value) => listHref(basePath, query, { sort: value }), label: () => tTable("sortHint") }}
    />
  );
}
