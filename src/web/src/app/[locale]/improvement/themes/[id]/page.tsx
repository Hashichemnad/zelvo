import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { ThemeActions } from "@/components/improvement/Improvement";
import { StateBadge } from "@/components/incidents/StateBadge";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { formatDateTime, formatNumber } from "@/lib/format";
import { recordHref, textIn, type ThemeNamedCount, type VoiceThemeDetail, type VoiceThemePage } from "@/lib/improvement";
import type { Locale } from "@/lib/incidents";
import { requireSignedIn } from "@/lib/signed-in";
import { PageHeader } from "@/components/ui";

export async function generateMetadata({ params }: PageProps<"/[locale]/improvement/themes/[id]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "improvement.themes" });
  return { title: t("title") };
}

/**
 * One customer voice theme (task P2): what customers say, its last 12 months by channel, service and
 * the requester's department (GOV-3), its complaints and suggestions (voice.read), the improvement
 * items made from it, and for improvement.manage rename, split, merge, dismiss and "Add to the register".
 */
export default async function VoiceThemePage({ params }: PageProps<"/[locale]/improvement/themes/[id]">) {
  const { locale, id } = await params;
  if (!/^[0-9a-f-]{36}$/i.test(id)) notFound();
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/improvement/themes/${id}`);
  const t = await getTranslations({ locale, namespace: "improvement.themes" });
  const tRegister = await getTranslations({ locale, namespace: "improvement.register" });
  const tReports = await getTranslations({ locale, namespace: "reports" });
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("improvement.read")) {
    return <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>;
  }
  const token = session.data.accessToken;
  const manage = permissions.includes("improvement.manage");
  const [detail, open, format] = await Promise.all([
    getJsonAs<VoiceThemeDetail>(`/api/v1/voice-themes/${id}`, token, tenant),
    manage ? getJsonAs<VoiceThemePage>("/api/v1/voice-themes?pageSize=100", token, tenant) : Promise.resolve(null),
    getDisplayFormat(),
  ]);
  if (!detail) notFound();
  const lang = locale as Locale;
  const display = { locale: lang, ...format };
  const n = (v: number) => formatNumber(v, locale, format.digits);
  const theme = detail.theme;
  const named = (rows: ThemeNamedCount[]) => rows.map((r, i) => ({ key: r.id ?? `none-${i}`, label: r.name ? textIn(r.name, lang) : tReports("labels.none"), count: r.count }));
  const list = (caption: string, rows: { key: string; label: string; count: number }[]) => (
    <section className="space-y-1">
      <h3 className="font-semibold">{caption}</h3>
      {rows.length === 0 ? <p className="text-ink-muted">{tReports("labels.empty")}</p> : (
        <ul className="space-y-1">{rows.map((r) => <li key={r.key} className="flex justify-between gap-3"><bdi>{r.label}</bdi><span className="tabular-nums">{n(r.count)}</span></li>)}</ul>
      )}
    </section>
  );

  return (
    <article aria-labelledby="theme-heading" className="space-y-6">
      <PageHeader titleId="theme-heading" title={<><span dir="auto">{textIn(theme.title, lang)}</span></>} back={{ href: "/improvement/themes", label: t("back") }} />
      {textIn(theme.description, lang) && <p className="max-w-3xl" dir="auto">{textIn(theme.description, lang)}</p>}
      <p>{t("counts", { complaints: n(theme.complaints), suggestions: n(theme.suggestions) })} · {t(`status.${theme.status}`)}
        {theme.confidence !== null && !theme.editedByPerson && <> · {t("confidence", { value: n(theme.confidence) })}</>}</p>
      {!theme.editedByPerson && theme.confidence !== null && <p className="text-sm text-ink-muted">{t("aiNote")}</p>}

      {detail.trend && (
        <section aria-labelledby="trend-heading" className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card">
          <h2 id="trend-heading" className="text-lg font-semibold">{t("trend")}</h2>
          <div className="grid gap-6 md:grid-cols-3">
            {list(tReports("headings.byChannel"), detail.trend.byChannel.map((c) => ({ key: c.key, label: tReports.has(`channels.${c.key}`) ? tReports(`channels.${c.key}`) : c.key, count: c.count })))}
            {list(tReports("headings.byService"), named(detail.trend.byService))}
            {list(t("byDepartment"), named(detail.trend.byDepartment))}
          </div>
        </section>
      )}

      {detail.items.length > 0 && (
        <section aria-labelledby="items-heading" className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card">
          <h2 id="items-heading" className="text-lg font-semibold">{t("items")}</h2>
          <ul className="space-y-1">
            {detail.items.map((i) => (
              <li key={i.id} className="flex flex-wrap gap-2">
                <Link href={`/improvement/${i.id}`} className="font-mono font-semibold text-brand underline-offset-4 hover:underline whitespace-nowrap" dir="ltr">{i.number}</Link>
                <span dir="auto">{textIn(i.title, lang)}</span>
                <span className="text-sm">{tRegister(`statuses.${i.status}`)}</span>
              </li>
            ))}
          </ul>
        </section>
      )}

      {detail.records && (
        <section aria-labelledby="records-heading" className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card">
          <h2 id="records-heading" className="text-lg font-semibold">{t("records", { count: detail.records.length })}</h2>
          <ul className="space-y-1" data-testid="theme-records">
            {detail.records.map((r) => (
              <li key={r.id} className="flex flex-wrap items-center gap-2">
                <Link href={recordHref(r)} className="font-mono font-semibold text-brand underline-offset-4 hover:underline whitespace-nowrap" dir="ltr">{r.number}</Link>
                <span dir="auto" className="min-w-0 break-words">{r.title}</span>
                <StateBadge state={r.state} />
                {r.review && <span className="text-sm">{tRegister(`reviews.${r.review}`)}</span>}
                <time dateTime={r.createdAt} className="text-sm text-ink-muted">{formatDateTime(new Date(r.createdAt), display)}</time>
              </li>
            ))}
          </ul>
        </section>
      )}

      {manage && theme.status === "Open" && (
        <ThemeActions detail={detail} others={(open?.items ?? []).filter((o) => o.id !== theme.id)} csrfToken={session.data.csrfToken} />
      )}
    </article>
  );
}
