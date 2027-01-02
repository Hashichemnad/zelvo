import { ClientChip } from "@/components/clients/ClientChip";
import { useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";
import { Localized } from "@/components/directory/common";
import { SlaCell } from "@/components/sla/SlaClocks";
import { DataTable, type Column } from "@/components/ui";
import { formatDateTime, type DateDisplayOptions } from "@/lib/format";
import type { Locale } from "@/lib/incidents";
import { listHref, type ListQuery } from "@/lib/list-query";
import type { CustomRecord } from "@/lib/records";

/** The sort values the record list accepts (`TicketSort` in the API). */
export const recordSorts = ["created", "-created", "updated", "-updated", "number", "-number", "title", "-title"];

/**
 * The records of one custom type on the DataTable (task U2): sortable number, title, raised and
 * last update; columns chosen on the device. Staff (the type's read permission) also see the
 * assignee and the SLA; requesters see the team only, never the agent.
 */
export function RecordTable({ records, typeKey, caption, staff, display, query }: {
  records: CustomRecord[];
  typeKey: string;
  caption: string;
  staff: boolean;
  display: DateDisplayOptions;
  query: ListQuery;
}) {
  const t = useTranslations("records.list");
  const tDetail = useTranslations("records.detail");
  const tTable = useTranslations("ui.table");
  const locale = display.locale as Locale;
  const basePath = `/records/${typeKey}`;
  const columns: Column<CustomRecord>[] = [
    {
      key: "number", header: t("number"), label: t("number"), sortKey: "number",
      cell: (r) => <span className="inline-flex flex-col items-start gap-1"><Link href={`${basePath}/${r.id}`} className="font-mono font-semibold text-brand underline-offset-4 hover:underline whitespace-nowrap" dir="ltr">{r.number}</Link><ClientChip kind="ticket" id={r.id} /></span>,
    },
    { key: "title", header: t("titleColumn"), label: t("titleColumn"), sortKey: "title", cell: (r) => <span dir="auto">{r.title}</span> },
    { key: "state", header: t("state"), label: t("state"), cell: (r) => <span className="inline-block rounded-pill border border-line px-2 py-0.5 text-xs font-semibold"><Localized text={r.stateOfType.name} locale={locale} /></span> },
    { key: "group", header: t("group"), label: t("group"), hideOnPhone: true, cell: (r) => (r.group ? <Localized text={r.group.name} locale={locale} /> : <span className="text-ink-muted">—</span>) },
    ...(staff
      ? [
          { key: "assignee", header: t("assignee"), label: t("assignee"), cell: (r: CustomRecord) => r.assignee?.displayName ?? <span className="text-ink-muted">—</span> },
          { key: "sla", header: t("sla"), label: t("sla"), cell: (r: CustomRecord) => <SlaCell clocks={r.sla} display={display} /> },
        ]
      : []),
    { key: "created", header: tDetail("created"), label: tDetail("created"), sortKey: "created", align: "end", hideOnPhone: true, cell: (r) => formatDateTime(new Date(r.createdAt), display) },
    { key: "updated", header: t("updated"), label: t("updated"), sortKey: "updated", align: "end", cell: (r) => formatDateTime(new Date(r.updatedAt), display) },
  ];
  return (
    <div data-testid="record-table">
      <DataTable
        id={staff ? `records-${typeKey}` : `records-${typeKey}-mine`}
        caption={caption}
        captionHidden
        columns={columns}
        rows={records}
        rowKey={(r) => r.id}
        rowTestId={(r) => `record-row-${r.number}`}
        sort={{ current: query.sort, href: (value) => listHref(basePath, query, { sort: value }), label: () => tTable("sortHint") }}
      />
    </div>
  );
}
