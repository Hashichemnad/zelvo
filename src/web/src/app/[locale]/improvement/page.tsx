import { getTranslations, setRequestLocale } from "next-intl/server";
import { ExportPdfButton } from "@/components/ExportPdfButton";
import { Pagination } from "@/components/incidents/IncidentTable";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { formatDay } from "@/lib/reports";
import { improvementStatuses, isOverdue, textIn, type ImprovementItemPage, type ImprovementStatus } from "@/lib/improvement";
import type { Locale } from "@/lib/incidents";
import { requireSignedIn } from "@/lib/signed-in";
import { PageHeader } from "@/components/ui";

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
  const cell = "border-b border-line px-3 py-2 text-start align-top";

  return (
    <section aria-labelledby="register-heading" className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <PageHeader titleId="register-heading" title={t("title")} />
        <div className="flex flex-wrap items-center gap-3">
          <Link href="/improvement/themes" className="px-2 py-2 font-semibold text-brand underline-offset-4 hover:underline" data-testid="nav-themes">{t("themesLink")}</Link>
          {permissions.includes("improvement.manage") && (
            <Link href="/improvement/new" className="rounded-control bg-brand px-4 py-2 font-semibold text-on-brand focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand" data-testid="new-improvement">{t("new")}</Link>
          )}
        </div>
      </div>
      <p className="max-w-3xl">{t("intro")}</p>
      <nav aria-label={t("statusFilter")}>
        <ul className="flex flex-wrap gap-2">
          {[null, ...improvementStatuses].map((s) => (
            <li key={s ?? "all"}>
              <Link href={s ? `/improvement?status=${s}` : "/improvement"} aria-current={s === status ? "page" : undefined}
                className={`inline-block rounded-md border px-3 py-1 font-semibold ${s === status ? "border-brand bg-brand text-surface" : "border-line text-brand"}`}>
                {s ? t(`statuses.${s}`) : t("all")}
              </Link>
            </li>
          ))}
        </ul>
      </nav>
      <div className="flex flex-wrap items-center gap-3" aria-label={t("exports")} role="group">
        <a href={exportPath("csv")} className="rounded-control border border-line px-3 py-1.5 text-sm font-semibold">{t("exportCsv")}</a>
        <a href={exportPath("xlsx")} className="rounded-control border border-line px-3 py-1.5 text-sm font-semibold">{t("exportExcel")}</a>
        <ExportPdfButton path="/improvement-items" csrfToken={session.data.csrfToken} />
      </div>
      {!items ? <p role="alert">{t("unavailable")}</p> : items.items.length === 0 ? <p role="status">{t("empty")}</p> : (
        <>
          <p role="status">{t("count", { count: items.totalCount })}</p>
          <div className="overflow-x-auto" tabIndex={0} role="region" aria-label={t("title")}>
            <table className="w-full min-w-[40rem] border-collapse" data-testid="improvement-table">
              <caption className="sr-only">{t("title")}</caption>
              <thead><tr>
                <th scope="col" className={cell}>{t("number")}</th>
                <th scope="col" className={cell}>{t("itemTitle")}</th>
                <th scope="col" className={cell}>{t("status")}</th>
                <th scope="col" className={cell}>{t("source")}</th>
                <th scope="col" className={cell}>{t("owner")}</th>
                <th scope="col" className={cell}>{t("targetDate")}</th>
              </tr></thead>
              <tbody>
                {items.items.map((item) => (
                  <tr key={item.id}>
                    <td className={cell}><Link href={`/improvement/${item.id}`} className="font-mono font-semibold text-brand underline-offset-4 hover:underline" dir="ltr">{item.number}</Link></td>
                    <td className={cell}><span dir="auto">{textIn(item.title, locale as Locale)}</span></td>
                    <td className={cell}>{t(`statuses.${item.status}`)}</td>
                    <td className={cell}>{t(`sources.${item.source}`)}</td>
                    <td className={cell}><span dir="auto">{item.owner?.displayName ?? (item.ownerGroup ? textIn(item.ownerGroup.name, locale as Locale) : "—")}</span></td>
                    <td className={cell}>
                      {item.targetDate ? formatDay(item.targetDate, display) : "—"}
                      {isOverdue(item, today) && <> <span className="font-semibold text-bad">{t("overdue")}</span></>}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pagination page={items.page} pageSize={items.pageSize} totalCount={items.totalCount} query={status ? { status } : {}} basePath="/improvement" />
        </>
      )}
    </section>
  );
}
