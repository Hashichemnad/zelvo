import { ClientChip } from "@/components/clients/ClientChip";
import { useTranslations } from "next-intl";
import { Localized } from "@/components/directory/common";
import { Badge, DataTable, type Column } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { formatDateTime, type DateDisplayOptions } from "@/lib/format";
import type { Locale } from "@/lib/incidents";
import { listHref, type ListQuery } from "@/lib/list-query";
import type { Problem } from "@/lib/problems";
import { ProblemStageBadge } from "./common";

/** The sort values the problem list's API accepts (task U2). */
export const problemSorts = ["created", "-created", "updated", "-updated", "number", "-number", "title", "-title"];

/** A problem's priority as a badge (P1 and P2 urgent); the level always written out. */
export function ProblemPriorityBadge({ priority }: { priority: number }) {
  return <Badge tone={priority <= 2 ? "bad" : priority === 3 ? "warn" : "neutral"}><span dir="ltr">{`P${priority}`}</span></Badge>;
}

/**
 * The staff problem list on the DataTable (task U2): number, title and last update sort the whole
 * list on the server; columns chosen on the device.
 */
export function ProblemTable({ problems, display, query, basePath = "/problems" }: {
  problems: Problem[];
  display: DateDisplayOptions;
  query: ListQuery;
  basePath?: string;
}) {
  const t = useTranslations("problems.list");
  const tTable = useTranslations("ui.table");
  const locale = display.locale as Locale;
  const columns: Column<Problem>[] = [
    {
      key: "number", header: t("number"), label: t("number"), sortKey: "number",
      cell: (p) => <span className="inline-flex flex-col items-start gap-1"><Link href={`${basePath}/${p.id}`} className="font-mono font-semibold text-brand underline-offset-4 hover:underline whitespace-nowrap" dir="ltr">{p.number}</Link><ClientChip kind="ticket" id={p.id} /></span>,
    },
    { key: "title", header: t("titleColumn"), label: t("titleColumn"), sortKey: "title", cell: (p) => <span dir="auto">{p.title}</span> },
    { key: "stage", header: t("stage"), label: t("stage"), cell: (p) => <ProblemStageBadge stage={p.stage} /> },
    { key: "priority", header: t("priority"), label: t("priority"), cell: (p) => <ProblemPriorityBadge priority={p.priority} /> },
    { key: "incidents", header: t("incidents"), label: t("incidents"), align: "end", cell: (p) => p.incidentCount },
    { key: "group", header: t("group"), label: t("group"), hideOnPhone: true, cell: (p) => (p.group ? <Localized text={p.group.name} locale={locale} /> : <span className="text-ink-muted">—</span>) },
    { key: "assignee", header: t("assignee"), label: t("assignee"), cell: (p) => p.assignee?.displayName ?? <span className="text-ink-muted">—</span> },
    { key: "updated", header: t("updated"), label: t("updated"), sortKey: "updated", align: "end", hideOnPhone: true, cell: (p) => formatDateTime(new Date(p.updatedAt), display) },
  ];
  return (
    <div data-testid="problem-table">
      <DataTable
        id="problems"
        caption={t("title")}
        captionHidden
        columns={columns}
        rows={problems}
        rowKey={(p) => p.id}
        rowTestId={(p) => `problem-row-${p.number}`}
        sort={{ current: query.sort, href: (value) => listHref(basePath, query, { sort: value }), label: () => tTable("sortHint") }}
      />
    </div>
  );
}
