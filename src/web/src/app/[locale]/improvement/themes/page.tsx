import { getTranslations, setRequestLocale } from "next-intl/server";
import { DetectThemesButton } from "@/components/improvement/Improvement";
import { Pagination } from "@/components/incidents/IncidentTable";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { formatNumber } from "@/lib/format";
import { textIn, voiceThemeStatuses, type VoiceThemePage, type VoiceThemeStatus, type VoiceThemeTrends } from "@/lib/improvement";
import type { Locale } from "@/lib/incidents";
import { requireSignedIn } from "@/lib/signed-in";
import { PageHeader } from "@/components/ui";

export async function generateMetadata({ params }: PageProps<"/[locale]/improvement/themes">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "improvement.themes" });
  return { title: t("title") };
}

/**
 * Customer voice themes (module 25, task P2; decision 17): complaints and suggestions Zelvo grouped
 * by their words and the AI named in both languages, largest first, with the last 12 months per
 * theme; "Look now" for improvement.manage.
 */
export default async function VoiceThemesPage({ params, searchParams }: PageProps<"/[locale]/improvement/themes">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/improvement/themes`);
  const t = await getTranslations({ locale, namespace: "improvement.themes" });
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
  const status: VoiceThemeStatus = (voiceThemeStatuses as readonly string[]).includes(value("status")) ? (value("status") as VoiceThemeStatus) : "Open";
  const pageNumber = Number(value("page"));
  const page = Number.isInteger(pageNumber) && pageNumber > 0 && pageNumber < 10000 ? pageNumber : 1;
  const token = session.data.accessToken;
  const [themes, trends, format] = await Promise.all([
    getJsonAs<VoiceThemePage>(`/api/v1/voice-themes?${new URLSearchParams({ status, page: String(page), pageSize: "20" })}`, token, tenant),
    status === "Open" ? getJsonAs<VoiceThemeTrends>("/api/v1/voice-themes/trends", token, tenant) : Promise.resolve(null),
    getDisplayFormat(),
  ]);
  const lang = locale as Locale;
  const n = (v: number) => formatNumber(v, locale, format.digits);
  const monthLabel = (month: string) => new Intl.DateTimeFormat(locale === "ar" ? "ar-AE" : "en-GB", {
    month: "short", year: "2-digit", calendar: format.calendar, numberingSystem: format.digits,
  }).format(new Date(`${month}-15T00:00:00Z`));

  return (
    <section aria-labelledby="themes-heading" className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <PageHeader titleId="themes-heading" title={t("title")} />
        <div className="flex flex-wrap items-start gap-3">
          <Link href="/improvement" className="px-2 py-2 font-semibold text-brand underline-offset-4 hover:underline">{t("register")}</Link>
          {permissions.includes("improvement.manage") && <DetectThemesButton csrfToken={session.data.csrfToken} />}
        </div>
      </div>
      <p className="max-w-3xl">{t("intro")}</p>
      <p className="max-w-3xl text-sm text-ink-muted">{t("aiNote")}</p>
      <nav aria-label={t("statuses")}>
        <ul className="flex flex-wrap gap-2">
          {voiceThemeStatuses.map((s) => (
            <li key={s}>
              <Link href={s === "Open" ? "/improvement/themes" : `/improvement/themes?status=${s}`} aria-current={s === status ? "page" : undefined}
                className={`inline-block rounded-md border px-3 py-1 font-semibold ${s === status ? "border-brand bg-brand text-surface" : "border-line text-brand"}`}>
                {t(`status.${s}`)}
              </Link>
            </li>
          ))}
        </ul>
      </nav>
      {!themes ? <p role="alert">{t("unavailable")}</p> : themes.items.length === 0 ? <p role="status">{t("empty")}</p> : (
        <>
          <p role="status">{t("count", { count: themes.totalCount })}</p>
          <ul className="space-y-4">
            {themes.items.map((theme) => {
              const trend = trends?.themes.find((x) => x.id === theme.id);
              return (
                <li key={theme.id} className="space-y-2 rounded-card border border-line p-(--space-card) bg-surface shadow-card" data-testid="voice-theme">
                  <h2 className="text-xl font-bold">
                    <Link href={`/improvement/themes/${theme.id}`} className="text-brand underline-offset-4 hover:underline" dir="auto">{textIn(theme.title, lang)}</Link>
                  </h2>
                  {textIn(theme.description, lang) && <p dir="auto">{textIn(theme.description, lang)}</p>}
                  <p>{t("counts", { complaints: n(theme.complaints), suggestions: n(theme.suggestions) })}</p>
                  {theme.dismissReason && <p><span className="font-semibold">{t("dismissedBecause")}</span> <span dir="auto">{theme.dismissReason}</span></p>}
                  {trend && trend.months.some((m) => m.count > 0) && (
                    <div className="overflow-x-auto" tabIndex={0} role="region" aria-label={`${textIn(theme.title, lang)}: ${t("lastMonths")}`}><table className="w-full max-w-xl text-sm">
                      <caption className="text-start font-semibold">{t("lastMonths")}</caption>
                      <thead><tr>{trend.months.map((m) => <th key={m.month} scope="col" className="px-1 text-center font-normal">{monthLabel(m.month)}</th>)}</tr></thead>
                      <tbody><tr>{trend.months.map((m) => <td key={m.month} className="px-1 text-center tabular-nums">{n(m.count)}</td>)}</tr></tbody>
                    </table></div>
                  )}
                </li>
              );
            })}
          </ul>
          <Pagination page={themes.page} pageSize={themes.pageSize} totalCount={themes.totalCount} query={status === "Open" ? {} : { status }} basePath="/improvement/themes" />
        </>
      )}
    </section>
  );
}
