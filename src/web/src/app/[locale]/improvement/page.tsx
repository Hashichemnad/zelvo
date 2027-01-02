import { ClientChip } from "@/components/clients/ClientChip";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { ExportPdfButton } from "@/components/ExportPdfButton";
import { FileSpreadsheet, FileText, Lightbulb, Plus } from "lucide-react";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { formatDay } from "@/lib/reports";
import { improvementStatuses, isOverdue, textIn, type ImprovementItemPage, type ImprovementStatus } from "@/lib/improvement";
import type { Locale } from "@/lib/incidents";
import { requireSignedIn } from "@/lib/signed-in";
import { Badge, DataTable, EmptyState, PageHeader, Pagination, SegmentNav, buttonClass } from "@/components/ui";

export async function generateMetadata({ params }: PageProps<"/[locale]/improvement">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "improvement.register" });
  return { title: t("title") };
}

/**
 * The continual improvement register (module 25, task P2; improvement.read): items with their
 * status, owner and target date, filtered by status; CSV, Excel and PDF exports as ISO/IEC 20000
 * evidence; team leads and administrators (improvement.manage) add items.
 */
export default async function ImprovementRegisterPage({ params, searchParams }: PageProps<"/[locale]/improvement">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/improvement`);
  const t = await getTranslations({ locale, namespace: "improvement.register" });
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("improvement.read")) {
    return (
      <section className="space-y-4">
        <PageHeader title={t("title")} />
        <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>
      </section>
    );
  }

  const raw = await searchParams;
  const value = (key: string) => (typeof raw[key] === "string" ? (raw[key] as string) : "");
  const status = (improvementStatuses as readonly string[]).includes(value("status")) ? (value("status") as ImprovementStatus) : null;
  const pageNumber = Number(value("page"));
  const page = Number.isInteger(pageNumber) && pageNumber > 0 && pageNumber < 10000 ? pageNumber : 1;
  const query = new URLSearchParams({ page: String(page), pageSize: "25" });
  if (status) query.set("status", status);
  const [items, format] = await Promise.all([
    getJsonAs<ImprovementItemPage>(`/api/v1/improvement-items?${query}`, session.data.accessToken, tenant),
    getDisplayFormat(),
  ]);
  const display = { locale: locale as Locale, ...format };
  const today = new Date().toISOString().slice(0, 10);
  // A file download through the API proxy, not a page of the app.
  const exportPath = (format: "csv" | "xlsx") => `/bff/api/v1/improvement-items/export?format=${format}`;
  const statusTone = { Proposed: "neutral", Approved: "brand", InProgress: "warn", Done: "ok", Rejected: "bad" } as const;
  const listHref = (n: number) => `/improvement?${new URLSearchParams({ ...(status ? { status } : {}), ...(n > 1 ? { page: String(n) } : {}) })}`;

  return (
    <section aria-labelledby="register-heading" className="space-y-(--space-gap)">
      <PageHeader
        titleId="register-heading"
        title={t("title")}
        description={t("intro")}
        actions={
          <>
            <Link href="/improvement/themes" className={buttonClass("secondary")} data-testid="nav-themes"><Lightbulb aria-hidden="true" className="size-4" />{t("themesLink")}</Link>
            {permissions.includes("improvement.manage") && (
              <Link href="/improvement/new" className={buttonClass("primary")} data-testid="new-improvement"><Plus aria-hidden="true" className="size-4" />{t("new")}</Link>
            )}
          </>
        }
      />
      <div className="flex flex-wrap items-center justify-between gap-3">
        <SegmentNav label={t("statusFilter")} items={[null, ...improvementStatuses].map((s) => ({
          key: s ?? "all", href: s ? `/improvement?status=${s}` : "/improvement", current: s === status, label: s ? t(`statuses.${s}`) : t("all"),
        }))} />
        <div className="flex flex-wrap items-center gap-2" aria-label={t("exports")} role="group">
          <a href={exportPath("csv")} className={buttonClass("secondary", "sm")}><FileText aria-hidden="true" className="size-4" />{t("exportCsv")}</a>
          <a href={exportPath("xlsx")} className={buttonClass("secondary", "sm")}><FileSpreadsheet aria-hidden="true" className="size-4" />{t("exportExcel")}</a>
          <ExportPdfButton path="/improvement-items" csrfToken={session.data.csrfToken} />
        </div>
      </div>
      {!items ? <p role="alert">{t("unavailable")}</p> : items.items.length === 0 ? <EmptyState title={<span role="status">{t("empty")}</span>} /> : (
        <>
          <p role="status" className="text-sm text-ink-muted">{t("count", { count: items.totalCount })}</p>
          <div data-testid="improvement-table">
            <DataTable
              caption={t("title")}
              captionHidden
              id="improvement"
              rows={items.items}
              rowKey={(item) => item.id}
              columns={[
                { key: "number", header: t("number"), cell: (item) => <span className="inline-flex flex-col items-start gap-1"><Link href={`/improvement/${item.id}`} className="font-mono font-semibold text-brand underline-offset-4 hover:underline whitespace-nowrap" dir="ltr">{item.number}</Link><ClientChip kind="improvement" id={item.id} /></span> },
                { key: "title", header: t("itemTitle"), label: t("itemTitle"), cell: (item) => <span dir="auto">{textIn(item.title, locale as Locale)}</span> },
                { key: "status", header: t("status"), label: t("status"), cell: (item) => <Badge tone={statusTone[item.status]} dot>{t(`statuses.${item.status}`)}</Badge> },
                { key: "source", header: t("source"), label: t("source"), hideOnPhone: true, cell: (item) => t(`sources.${item.source}`) },
                { key: "owner", header: t("owner"), label: t("owner"), hideOnPhone: true, cell: (item) => <span dir="auto">{item.owner?.displayName ?? (item.ownerGroup ? textIn(item.ownerGroup.name, locale as Locale) : "—")}</span> },
                { key: "target", header: t("targetDate"), label: t("targetDate"), cell: (item) => (
                  <span className="inline-flex flex-wrap items-center gap-2">
                    {item.targetDate ? formatDay(item.targetDate, display) : "—"}
                    {isOverdue(item, today) && <Badge tone="bad">{t("overdue")}</Badge>}
                  </span>
                ) },
              ]}
            />
          </div>
          <Pagination page={items.page} pageSize={items.pageSize} totalCount={items.totalCount} href={listHref} />
        </>
      )}
    </section>
  );
}
