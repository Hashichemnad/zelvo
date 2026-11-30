import { getTranslations, setRequestLocale } from "next-intl/server";
import { Pagination } from "@/components/incidents/IncidentTable";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { formatDateTime } from "@/lib/format";
import type { Locale } from "@/lib/incidents";
import { reviewStatuses, textIn, type ReviewPage, type ReviewStatus } from "@/lib/reviews";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/reviews">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "reviews" });
  return { title: t("title") };
}

/**
 * Post-incident reviews (module 24, task P1; reviews.read): each with its incident, status, the
 * action items still to raise and the open tasks, filtered by status. Staff only.
 */
export default async function ReviewsPage({ params, searchParams }: PageProps<"/[locale]/reviews">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/reviews`);
  const t = await getTranslations({ locale, namespace: "reviews" });
  if (!(user?.permissions ?? []).includes("reviews.read")) {
    return (
      <section className="space-y-4">
        <h1 className="text-3xl font-bold text-brand">{t("title")}</h1>
        <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>
      </section>
    );
  }

  const raw = await searchParams;
  const value = (key: string) => (typeof raw[key] === "string" ? (raw[key] as string) : "");
  const status = (reviewStatuses as readonly string[]).includes(value("status")) ? (value("status") as ReviewStatus) : null;
  const pageNumber = Number(value("page"));
  const page = Number.isInteger(pageNumber) && pageNumber > 0 && pageNumber < 10000 ? pageNumber : 1;
  const query = new URLSearchParams({ page: String(page), pageSize: "25" });
  if (status) query.set("status", status);
  const [reviews, format] = await Promise.all([
    getJsonAs<ReviewPage>(`/api/v1/incident-reviews?${query}`, session.data.accessToken, tenant),
    getDisplayFormat(),
  ]);
  const lang = locale as Locale;
  const display = { locale: lang, ...format };
  const cell = "border-b border-line px-3 py-2 text-start align-top";

  return (
    <section aria-labelledby="reviews-heading" className="space-y-6">
      <h1 id="reviews-heading" className="text-3xl font-bold text-brand">{t("title")}</h1>
      <p className="max-w-3xl">{t("intro")}</p>
      <nav aria-label={t("statusFilter")}>
        <ul className="flex flex-wrap gap-2">
          {[null, ...reviewStatuses].map((s) => (
            <li key={s ?? "all"}>
              <Link href={s ? `/reviews?status=${s}` : "/reviews"} aria-current={s === status ? "page" : undefined}
                className={`inline-block rounded-md border px-3 py-1 font-semibold ${s === status ? "border-brand bg-brand text-surface" : "border-line text-brand"}`}>
                {s ? t(`statuses.${s}`) : t("all")}
              </Link>
            </li>
          ))}
        </ul>
      </nav>
      {!reviews ? <p role="alert">{t("unavailable")}</p> : reviews.items.length === 0 ? <p role="status">{t("empty")}</p> : (
        <>
          <p role="status">{t("count", { count: reviews.totalCount })}</p>
          <div className="overflow-x-auto" tabIndex={0} role="region" aria-label={t("title")}>
            <table className="w-full min-w-[40rem] border-collapse" data-testid="reviews-table">
              <caption className="sr-only">{t("title")}</caption>
              <thead><tr>
                <th scope="col" className={cell}>{t("number")}</th>
                <th scope="col" className={cell}>{t("reviewTitle")}</th>
                <th scope="col" className={cell}>{t("incident")}</th>
                <th scope="col" className={cell}>{t("status")}</th>
                <th scope="col" className={cell}>{t("followUpColumn")}</th>
                <th scope="col" className={cell}>{t("updated")}</th>
              </tr></thead>
              <tbody>
                {reviews.items.map((r) => (
                  <tr key={r.id}>
                    <td className={cell}><Link href={`/reviews/${r.id}`} className="font-mono font-semibold text-brand underline-offset-4 hover:underline" dir="ltr">{r.number}</Link></td>
                    <td className={cell}><span dir="auto">{textIn(r.title, lang)}</span></td>
                    <td className={cell}><Link href={`/incidents/${r.incident.id}`} className="font-mono text-brand underline-offset-4 hover:underline" dir="ltr">{r.incident.number}</Link></td>
                    <td className={cell}>{t(`statuses.${r.status}`)}</td>
                    <td className={cell}>{t("followUpCounts", { proposed: r.proposedActions, open: r.openTasks })}</td>
                    <td className={cell}>{formatDateTime(new Date(r.updatedAt), display)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pagination page={reviews.page} pageSize={reviews.pageSize} totalCount={reviews.totalCount} query={status ? { status } : {}} basePath="/reviews" />
        </>
      )}
    </section>
  );
}
