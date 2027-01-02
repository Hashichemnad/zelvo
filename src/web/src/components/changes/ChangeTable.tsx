import { ClientChip } from "@/components/clients/ClientChip";
import { useTranslations } from "next-intl";
import { Localized } from "@/components/directory/common";
import { DataTable, type Column } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import type { Change } from "@/lib/changes";
import { formatDateTime, type DateDisplayOptions } from "@/lib/format";
import type { Locale } from "@/lib/incidents";
import { listHref, type ListQuery } from "@/lib/list-query";
import { ChangeStageBadge, RiskBadge } from "./common";

/** The sort values the change list's API accepts (task U2). */
export const changeSorts = ["created", "-created", "updated", "-updated", "number", "-number", "title", "-title"];

/**
 * The staff change list on the DataTable (task U2): number, title and last update sort the whole
 * list on the server; columns chosen on the device.
 */
export function ChangeTable({ changes, display, query, basePath = "/changes" }: {
  changes: Change[];
  display: DateDisplayOptions;
  query: ListQuery;
  basePath?: string;
}) {
  const t = useTranslations("changes.list");
  const tKinds = useTranslations("changes.kinds");
  const tTable = useTranslations("ui.table");
  const locale = display.locale as Locale;
  const columns: Column<Change>[] = [
    {
      key: "number", header: t("number"), label: t("number"), sortKey: "number",
      cell: (c) => <span className="inline-flex flex-col items-start gap-1"><Link href={`${basePath}/${c.id}`} className="font-mono font-semibold text-brand underline-offset-4 hover:underline whitespace-nowrap" dir="ltr">{c.number}</Link><ClientChip kind="ticket" id={c.id} /></span>,
    },
    { key: "title", header: t("titleColumn"), label: t("titleColumn"), sortKey: "title", cell: (c) => <span dir="auto">{c.title}</span> },
    { key: "kind", header: t("kind"), label: t("kind"), cell: (c) => tKinds(c.kind) },
    { key: "stage", header: t("stage"), label: t("stage"), cell: (c) => <ChangeStageBadge stage={c.stage} /> },
    { key: "risk", header: t("risk"), label: t("risk"), cell: (c) => <RiskBadge level={c.riskLevel} /> },
    { key: "window", header: t("window"), label: t("window"), cell: (c) => (c.plannedStart ? formatDateTime(new Date(c.plannedStart), display) : <span className="text-ink-muted">—</span>) },
    { key: "group", header: t("group"), label: t("group"), hideOnPhone: true, cell: (c) => (c.group ? <Localized text={c.group.name} locale={locale} /> : <span className="text-ink-muted">—</span>) },
    { key: "assignee", header: t("assignee"), label: t("assignee"), cell: (c) => c.assignee?.displayName ?? <span className="text-ink-muted">—</span> },
    { key: "updated", header: t("updated"), label: t("updated"), sortKey: "updated", align: "end", hideOnPhone: true, cell: (c) => formatDateTime(new Date(c.updatedAt), display) },
  ];
  return (
    <div data-testid="change-table">
      <DataTable
        id="changes"
        caption={t("title")}
        captionHidden
        columns={columns}
        rows={changes}
        rowKey={(c) => c.id}
        rowTestId={(c) => `change-row-${c.number}`}
        sort={{ current: query.sort, href: (value) => listHref(basePath, query, { sort: value }), label: () => tTable("sortHint") }}
      />
    </div>
  );
}
