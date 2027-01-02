import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { Localized } from "@/components/directory/common";
import { ImprovementItemActions, UnlinkButton } from "@/components/improvement/Improvement";
import { StateBadge } from "@/components/incidents/StateBadge";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { formatDateTime } from "@/lib/format";
import { isOverdue, recordHref, textIn, type ImprovementItem } from "@/lib/improvement";
import type { Locale } from "@/lib/incidents";
import { formatDay } from "@/lib/reports";
import { requireSignedIn } from "@/lib/signed-in";
import { RecordHeader } from "@/components/ui";

export async function generateMetadata({ params }: PageProps<"/[locale]/improvement/[id]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "improvement.register" });
  return { title: t("title") };
}

/**
 * One improvement item (task P2): its description, benefits, owner and target, the records linked
 * to it (suggestions with their review, changes with their outcome) and, for improvement.manage,
 * its next statuses, target date and links.
 */
export default async function ImprovementItemPage({ params }: PageProps<"/[locale]/improvement/[id]">) {
  const { locale, id } = await params;
  if (!/^[0-9a-f-]{36}$/i.test(id)) notFound();
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/improvement/${id}`);
  const t = await getTranslations({ locale, namespace: "improvement.register" });
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("improvement.read")) {
    return <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>;
  }
  const [item, format] = await Promise.all([
    getJsonAs<ImprovementItem>(`/api/v1/improvement-items/${id}`, session.data.accessToken, tenant),
    getDisplayFormat(),
  ]);
  if (!item) notFound();
  const lang = locale as Locale;
  const display = { locale: lang, ...format };
  const today = new Date().toISOString().slice(0, 10);
  const manage = permissions.includes("improvement.manage");
  const fact = "grid gap-1 sm:grid-cols-[12rem_1fr]";

  return (
    <article aria-labelledby="item-heading" className="space-y-6">
      <RecordHeader client={{ kind: "improvement", id: item.id }} backHref="/improvement" backLabel={t("back")} number={item.number} headingId="item-heading" title={textIn(item.title, lang)} />
      <dl className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) shadow-card">
        <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("status")}</dt><dd data-testid="item-status">{t(`statuses.${item.status}`)}
          {isOverdue(item, today) && <> <span className="font-semibold text-bad">{t("overdue")}</span></>}</dd></div>
        <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("source")}</dt><dd>{t(`sources.${item.source}`)}
          {item.theme && <> · <Link href={`/improvement/themes/${item.theme.id}`} className="text-brand underline-offset-4 hover:underline"><Localized text={item.theme.title} locale={lang} /></Link></>}</dd></div>
        <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("owner")}</dt><dd><span dir="auto">{item.owner?.displayName ?? "—"}</span>{item.ownerGroup && <> · <Localized text={item.ownerGroup.name} locale={lang} /></>}</dd></div>
        <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("targetDate")}</dt><dd>{item.targetDate ? formatDay(item.targetDate, display) : "—"}</dd></div>
        {item.completedAt && <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("completedAt")}</dt><dd>{formatDateTime(new Date(item.completedAt), display)}</dd></div>}
        {item.rejectionReason && <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("rejectReason")}</dt><dd dir="auto">{item.rejectionReason}</dd></div>}
        <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("description")}</dt><dd dir="auto" className="whitespace-pre-line"><Localized text={item.description} locale={lang} /></dd></div>
        <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("benefitExpected")}</dt><dd dir="auto"><Localized text={item.benefitExpected} locale={lang} /></dd></div>
        <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("benefitAchieved")}</dt><dd dir="auto"><Localized text={item.benefitAchieved} locale={lang} /></dd></div>
      </dl>

      <section aria-labelledby="links-heading" className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card">
        <h2 id="links-heading" className="text-lg font-semibold">{t("links", { count: item.linkCount })}</h2>
        {(item.links ?? []).length === 0 ? <p>{t("noLinks")}</p> : (
          <ul className="space-y-1" data-testid="item-links">
            {(item.links ?? []).map((l) => (
              <li key={l.id} className="flex flex-wrap items-center gap-2">
                <Link href={recordHref(l)} className="font-mono font-semibold text-brand underline-offset-4 hover:underline whitespace-nowrap" dir="ltr">{l.number}</Link>
                <span dir="auto" className="min-w-0 break-words">{l.title}</span>
                <StateBadge state={l.state} />
                {l.review && <span className="text-sm">{t(`reviews.${l.review}`)}</span>}
                {l.outcome && <span className="text-sm">{t(`outcomes.${l.outcome}`)}</span>}
                {manage && <UnlinkButton itemId={item.id} ticketId={l.id} csrfToken={session.data.csrfToken} label={t("unlink", { number: l.number })} />}
              </li>
            ))}
          </ul>
        )}
        <p className="text-sm text-ink-muted">{t("toldExplained")}</p>
      </section>

      {manage && <ImprovementItemActions item={item} csrfToken={session.data.csrfToken} meId={user?.id ?? null} />}
    </article>
  );
}
