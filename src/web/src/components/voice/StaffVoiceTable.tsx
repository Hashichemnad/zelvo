import { ClientChip } from "@/components/clients/ClientChip";
import { useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";
import { Localized } from "@/components/directory/common";
import { StateBadge } from "@/components/incidents/StateBadge";
import { SlaCell } from "@/components/sla/SlaClocks";
import { DataTable, type Column } from "@/components/ui";
import { formatDateTime, type DateDisplayOptions } from "@/lib/format";
import type { Locale } from "@/lib/incidents";
import { listHref, type ListQuery } from "@/lib/list-query";
import type { VoiceRecord } from "@/lib/voice";

/** The sort values the customer voice list accepts (`TicketSort` in the API). */
export const voiceSorts = ["created", "-created", "updated", "-updated", "number", "-number", "title", "-title"];

/**
 * Complaints, inquiries and suggestions for staff on the DataTable (task U2): sortable number,
 * title, received and last update; columns chosen on the device; the SLA as the most urgent clock.
 */
export function StaffVoiceTable({ records, display, query, basePath = "/customer-voice" }: {
  records: VoiceRecord[];
  display: DateDisplayOptions;
  query: ListQuery;
  basePath?: string;
}) {
  const t = useTranslations("voice");
  const tList = useTranslations("voice.staff.list");
  const tTable = useTranslations("ui.table");
  const locale = display.locale as Locale;
  const columns: Column<VoiceRecord>[] = [
    {
      key: "number", header: t("fields.number"), label: t("fields.number"), sortKey: "number",
      cell: (r) => <span className="inline-flex flex-col items-start gap-1"><Link href={`${basePath}/${r.id}`} className="font-mono font-semibold text-brand underline-offset-4 hover:underline whitespace-nowrap" dir="ltr">{r.number}</Link><ClientChip kind="ticket" id={r.id} /></span>,
    },
    { key: "type", header: t("fields.type"), label: t("fields.type"), cell: (r) => t(`types.${r.type}`) },
    { key: "title", header: t("fields.title"), label: t("fields.title"), sortKey: "title", cell: (r) => <span dir="auto">{r.title}</span> },
    { key: "state", header: t("fields.state"), label: t("fields.state"), cell: (r) => <StateBadge state={r.state} /> },
    { key: "requester", header: t("fields.requester"), label: t("fields.requester"), hideOnPhone: true, cell: (r) => (r.anonymous ? t("anonymous") : r.requester?.displayName ?? "—") },
    { key: "group", header: t("staff.group"), label: t("staff.group"), hideOnPhone: true, cell: (r) => (r.group ? <Localized text={r.group.name} locale={locale} /> : <span className="text-ink-muted">—</span>) },
    { key: "assignee", header: t("fields.assignee"), label: t("fields.assignee"), cell: (r) => r.assignee?.displayName ?? <span className="text-ink-muted">{t("nobody")}</span> },
    { key: "sla", header: tList("sla"), label: tList("sla"), cell: (r) => <SlaCell clocks={r.sla} display={display} /> },
    { key: "created", header: t("fields.created"), label: t("fields.created"), sortKey: "created", align: "end", cell: (r) => formatDateTime(new Date(r.createdAt), display) },
    { key: "updated", header: tList("updated"), label: tList("updated"), sortKey: "updated", align: "end", hideOnPhone: true, cell: (r) => formatDateTime(new Date(r.updatedAt), display) },
  ];
  return (
    <div data-testid="voice-table">
      <DataTable
        id="customer-voice"
        caption={t("staff.title")}
        captionHidden
        columns={columns}
        rows={records}
        rowKey={(r) => r.id}
        rowTestId={(r) => `voice-row-${r.number}`}
        sort={{ current: query.sort, href: (value) => listHref(basePath, query, { sort: value }), label: () => tTable("sortHint") }}
      />
    </div>
  );
}
