import { ClientChip } from "@/components/clients/ClientChip";
import { useTranslations } from "next-intl";
import { Localized } from "@/components/directory/common";
import { DataTable, type Column } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import type { CiSummary } from "@/lib/cmdb";
import type { Locale } from "@/lib/incidents";
import { CiStatusBadge, FamilyLabel } from "./common";

/**
 * The configuration item list on the DataTable (task U2): number, name, class with its family,
 * status (and "No longer reported"), owner group and location, columns chosen on the device. The
 * CMDB's item list has no server-side sort, so no header sorts.
 */
export function CiTable({ items, locale }: { items: CiSummary[]; locale: Locale }) {
  const t = useTranslations("cmdb.list");
  const columns: Column<CiSummary>[] = [
    {
      key: "number", header: t("number"), label: t("number"),
      cell: (item) => <span className="inline-flex flex-col items-start gap-1"><Link href={`/cmdb/${item.id}`} className="font-mono font-semibold text-brand underline-offset-4 hover:underline whitespace-nowrap" dir="ltr">{item.number}</Link><ClientChip kind="configuration-item" id={item.id} /></span>,
    },
    { key: "name", header: t("name"), label: t("name"), cell: (item) => <span dir="auto">{item.name}</span> },
    {
      key: "class", header: t("class"), label: t("class"),
      cell: (item) => (
        <>
          <Localized text={item.class.path} locale={locale} />
          <span className="block text-xs text-ink-muted"><FamilyLabel family={item.class.family} /></span>
        </>
      ),
    },
    {
      key: "status", header: t("status"), label: t("status"),
      cell: (item) => (
        <>
          <CiStatusBadge status={item.status} />
          {item.missingSince && <span className="mt-1 block text-xs font-semibold text-bad">{t("notReported")}</span>}
        </>
      ),
    },
    { key: "group", header: t("group"), label: t("group"), hideOnPhone: true, cell: (item) => (item.ownerGroup ? <Localized text={item.ownerGroup.name} locale={locale} /> : "—") },
    { key: "location", header: t("location"), label: t("location"), hideOnPhone: true, cell: (item) => (item.location ? <Localized text={item.location.path} locale={locale} /> : "—") },
  ];
  return (
    <div data-testid="ci-table">
      <DataTable id="cmdb-items" caption={t("title")} captionHidden columns={columns} rows={items} rowKey={(item) => item.id} rowTestId={(item) => `ci-row-${item.number}`} />
    </div>
  );
}
