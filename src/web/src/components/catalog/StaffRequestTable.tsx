import { ClientChip } from "@/components/clients/ClientChip";
import { useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";
import { Localized } from "@/components/directory/common";
import { StateBadge } from "@/components/incidents/StateBadge";
import { SlaCell } from "@/components/sla/SlaClocks";
import { DataTable, type Column } from "@/components/ui";
import type { ServiceRequest } from "@/lib/catalog";
import { formatDateTime, type DateDisplayOptions } from "@/lib/format";
import type { Locale } from "@/lib/incidents";
import { listHref, type ListQuery } from "@/lib/list-query";

/** The sort values the service request list accepts (`TicketSort` in the API). */
export const requestSorts = ["created", "-created", "updated", "-updated", "number", "-number", "title", "-title"];

/**
 * The staff service request list on the DataTable (task U2): sortable number, title, requested and
 * last update; columns chosen on the device; the SLA as the most urgent clock.
 */
export function StaffRequestTable({ requests, display, query, basePath = "/requests" }: {
  requests: ServiceRequest[];
  display: DateDisplayOptions;
  query: ListQuery;
  basePath?: string;
}) {
  const t = useTranslations("catalog.requests");
  const tList = useTranslations("catalog.requests.list");
  const tTable = useTranslations("ui.table");
  const locale = display.locale as Locale;
  const columns: Column<ServiceRequest>[] = [
    {
      key: "number", header: t("number"), label: t("number"), sortKey: "number",
      cell: (r) => <span className="inline-flex flex-col items-start gap-1"><Link href={`${basePath}/${r.id}`} className="font-mono font-semibold text-brand underline-offset-4 hover:underline whitespace-nowrap" dir="ltr">{r.number}</Link><ClientChip kind="ticket" id={r.id} /></span>,
    },
    { key: "title", header: tList("title"), label: tList("title"), sortKey: "title", cell: (r) => <span dir="auto">{r.title}</span> },
    { key: "service", header: t("service"), label: t("service"), hideOnPhone: true, cell: (r) => (r.service ? <Localized text={r.service.name} locale={locale} /> : <span className="text-ink-muted">—</span>) },
    { key: "state", header: t("state"), label: t("state"), cell: (r) => <StateBadge state={r.state} /> },
    { key: "requester", header: t("requester"), label: t("requester"), hideOnPhone: true, cell: (r) => r.requester.displayName ?? "—" },
    { key: "group", header: t("group"), label: t("group"), hideOnPhone: true, cell: (r) => (r.group ? <Localized text={r.group.name} locale={locale} /> : <span className="text-ink-muted">—</span>) },
    { key: "assignee", header: t("assignee"), label: t("assignee"), cell: (r) => r.assignee?.displayName ?? <span className="text-ink-muted">{t("nobody")}</span> },
    { key: "sla", header: tList("sla"), label: tList("sla"), cell: (r) => <SlaCell clocks={r.sla} display={display} /> },
    { key: "created", header: t("created"), label: t("created"), sortKey: "created", align: "end", cell: (r) => formatDateTime(new Date(r.createdAt), display) },
    { key: "updated", header: tList("updated"), label: tList("updated"), sortKey: "updated", align: "end", hideOnPhone: true, cell: (r) => formatDateTime(new Date(r.updatedAt), display) },
  ];
  return (
    <div data-testid="request-table">
      <DataTable
        id="service-requests"
        caption={t("title")}
        captionHidden
        columns={columns}
        rows={requests}
        rowKey={(r) => r.id}
        rowTestId={(r) => `request-row-${r.number}`}
        sort={{ current: query.sort, href: (value) => listHref(basePath, query, { sort: value }), label: () => tTable("sortHint") }}
      />
    </div>
  );
}
