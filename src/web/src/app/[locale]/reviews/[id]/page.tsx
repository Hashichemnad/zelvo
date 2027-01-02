import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { Localized } from "@/components/directory/common";
import { ExportPdfButton } from "@/components/ExportPdfButton";
import { EntryText, ReviewActions, ReviewApproval, ReviewEditor } from "@/components/reviews/Reviews";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import type { GroupSummary } from "@/lib/directory";
import { getDisplayFormat } from "@/lib/display";
import { formatDateTime } from "@/lib/format";
import type { Locale } from "@/lib/incidents";
import { formatDay } from "@/lib/reports";
import { reviewSections, sourceHref, textIn, type Review } from "@/lib/reviews";
import { requireSignedIn } from "@/lib/signed-in";
import { RecordHeader } from "@/components/ui";

export async function generateMetadata({ params }: PageProps<"/[locale]/reviews/[id]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "reviews" });
  return { title: t("title") };
}

/**
 * One post-incident review (module 24, task P1): the impact figures, each section with the
 * timeline entries it rests on, the timeline with each entry's source, the action items and what
 * they became, links to the incident, its problems and changes, and the PDF. Incident managers
 * edit drafts, approve reviews sent for approval and raise action items.
 */
export default async function ReviewPage({ params }: PageProps<"/[locale]/reviews/[id]">) {
  const { locale, id } = await params;
  if (!/^[0-9a-f-]{36}$/i.test(id)) notFound();
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/reviews/${id}`);
  const t = await getTranslations({ locale, namespace: "reviews" });
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("reviews.read")) {
    return <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>;
  }
  const token = session.data.accessToken;
  const [review, format, aiStatus, groups] = await Promise.all([
    getJsonAs<Review>(`/api/v1/incident-reviews/${id}`, token, tenant),
    getDisplayFormat(),
    getJsonAs<{ features: { feature: string; available: boolean }[] }>("/api/v1/ai/status", token, tenant),
    permissions.includes("directory.read") ? getJsonAs<GroupSummary[]>("/api/v1/groups", token, tenant) : Promise.resolve(null),
  ]);
  if (!review) notFound();
  const lang = locale as Locale;
  const display = { locale: lang, ...format };
  const aiAvailable = aiStatus?.features.some((f) => f.feature === "incidentReview" && f.available) ?? false;
  const facts = review.impactFacts;
  const fact = "grid gap-1 sm:grid-cols-[14rem_1fr]";
  const cell = "border-b border-line px-3 py-(--space-row) text-start align-top";
  const visible = review.timeline.filter((e) => !e.hidden);
  const activeGroups = (groups ?? []).filter((g) => g.active).map((g) => ({ id: g.id, name: g.name }));

  return (
    <article aria-labelledby="review-heading" className="space-y-6">
      <RecordHeader client={{ kind: "ticket", id: review.review.incident.id }} backHref="/reviews" backLabel={t("back")} number={review.review.number} headingId="review-heading" title={textIn(review.review.title, lang)} summary={t("blameless")} actions={<><ExportPdfButton path={`/incident-reviews/${review.review.id}`} csrfToken={session.data.csrfToken} /></>} />

      <dl className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) shadow-card">
        <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("status")}</dt><dd data-testid="review-status">{t(`statuses.${review.review.status}`)}</dd></div>
        <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("incident")}</dt><dd>
          <Link href={`/incidents/${review.review.incident.id}`} className="font-mono font-semibold text-brand underline-offset-4 hover:underline whitespace-nowrap" dir="ltr">{review.review.incident.number}</Link>
          {" "}<span dir="auto">{review.review.incident.title}</span></dd></div>
        {review.problems.length > 0 && <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("problems")}</dt><dd className="flex flex-wrap gap-2">
          {review.problems.map((p) => <Link key={p.id} href={`/problems/${p.id}`} className="font-mono text-brand underline-offset-4 hover:underline whitespace-nowrap" dir="ltr">{p.number}</Link>)}</dd></div>}
        {review.changes.length > 0 && <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("changes")}</dt><dd className="flex flex-wrap gap-2">
          {review.changes.map((c) => <Link key={c.id} href={`/changes/${c.id}`} className="font-mono text-brand underline-offset-4 hover:underline whitespace-nowrap" dir="ltr">{c.number}</Link>)}</dd></div>}
        {review.submittedBy && review.submittedAt && <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("submittedBy")}</dt><dd>{review.submittedBy.displayName} · {formatDateTime(new Date(review.submittedAt), display)}</dd></div>}
        {review.approvedBy && review.review.approvedAt && <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("approvedBy")}</dt><dd>{review.approvedBy.displayName} · {formatDateTime(new Date(review.review.approvedAt), display)}</dd></div>}
        {review.returnReason && review.review.status === "Draft" && <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("returnedBecause")}</dt><dd dir="auto">{review.returnReason}</dd></div>}
        {review.draftedAt && <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("draftedAt")}</dt><dd>{formatDateTime(new Date(review.draftedAt), display)}</dd></div>}
      </dl>

      {facts && (
        <section aria-labelledby="impact-heading" className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card">
          <h2 id="impact-heading" className="text-lg font-semibold">{t("impactFacts")}</h2>
          <dl className="space-y-1" data-testid="impact-facts">
            <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("facts.priority")}</dt><dd>{`P${facts.priority}`}{facts.major ? ` · ${t("facts.major")}` : ""}</dd></div>
            <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("facts.duration")}</dt><dd>{facts.durationMinutes === null ? "—" : t("facts.minutes", { count: facts.durationMinutes })}</dd></div>
            <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("facts.children")}</dt><dd>{facts.childIncidents}</dd></div>
            <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("facts.requesters")}</dt><dd>{facts.requesters}</dd></div>
            <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("facts.services")}</dt><dd dir={facts.services.length === 0 ? undefined : "auto"}>{facts.services.length === 0 ? "—" : facts.services.map((s) => s.name).join(lang === "ar" ? "، " : ", ")}</dd></div>
            <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("facts.people")}</dt><dd>{facts.peopleAffected}</dd></div>
            <div className={fact}><dt className="text-sm font-semibold text-ink-muted">{t("facts.alerts")}</dt><dd>{facts.alerts}</dd></div>
            {facts.sla.map((s) => (
              <div key={s.metric} className={fact}><dt className="text-sm font-semibold text-ink-muted">{t(`facts.sla.${s.metric}`)}</dt><dd>{s.breached ? t("facts.breached") : t("facts.met")}</dd></div>
            ))}
          </dl>
        </section>
      )}

      {reviewSections.map((s) => (
        <section key={s} aria-labelledby={`${s}-heading`} className="space-y-1">
          <h2 id={`${s}-heading`} className="text-xl font-bold">{t(`sections.${s}`)}</h2>
          <p dir="auto" className="whitespace-pre-line">{textIn(review[s], lang) || "—"}</p>
          {(review.sources[s] ?? []).length > 0 && (
            <p className="text-sm text-ink-muted">{t("basedOn")} {(review.sources[s] ?? []).map((r, i) => (
              <span key={r}>{i > 0 && ", "}<a href={`#entry-${r}`} className="font-mono text-brand underline whitespace-nowrap" dir="ltr">{r}</a></span>
            ))}</p>
          )}
        </section>
      ))}

      <section aria-labelledby="actions-heading" className="space-y-2">
        <h2 id="actions-heading" className="text-xl font-bold">{t("actions")}</h2>
        {review.actions.length === 0 ? <p>{t("noActions")}</p> : (
          <ul className="space-y-2" data-testid="review-actions">
            {review.actions.map((a) => (
              <li key={a.id} className="rounded-card border border-line p-(--space-card) bg-surface shadow-card">
                <p className="font-semibold" dir="auto"><Localized text={a.title} locale={lang} /></p>
                {(a.description.en || a.description.ar) && <p dir="auto" className="text-sm"><Localized text={a.description} locale={lang} /></p>}
                <p className="text-sm">
                  {t(`kinds.${a.kind}`)} · {t(`actionStates.${a.state}`)}
                  {a.ownerGroup && <> · <Localized text={a.ownerGroup.name} locale={lang} /></>}
                  {a.owner && <> · <span dir="auto">{a.owner.displayName}</span></>}
                  {a.dueDate && <> · {t("due", { date: formatDay(a.dueDate, display) })}</>}
                  {a.task && <> · {t(`taskStates.${a.task.state}`)}{a.task.overdue && <> <span className="font-semibold text-bad">{t("overdue")}</span></>}</>}
                  {a.ticket && <> · <Link href={a.ticket.type === "Change" ? `/changes/${a.ticket.id}` : `/problems/${a.ticket.id}`} className="font-mono text-brand underline whitespace-nowrap" dir="ltr">{a.ticket.number}</Link></>}
                  {a.improvementItem && <> · <Link href={`/improvement/${a.improvementItem.id}`} className="font-mono text-brand underline whitespace-nowrap" dir="ltr">{a.improvementItem.number}</Link></>}
                  {a.proposedByAi && <> · {t("byAi")}</>}
                </p>
                {a.sources.length > 0 && <p className="text-sm text-ink-muted">{t("basedOn")} <span dir="ltr">{a.sources.join(", ")}</span></p>}
              </li>
            ))}
          </ul>
        )}
      </section>

      <section aria-labelledby="timeline-heading" className="space-y-2">
        <h2 id="timeline-heading" className="text-xl font-bold">{t("timeline")}</h2>
        <p className="text-sm text-ink-muted">{t("timelineHelp")}</p>
        {visible.length === 0 ? <p>{t("noTimeline")}</p> : (
          <div className="overflow-x-auto rounded-card border border-line bg-surface shadow-card" tabIndex={0} role="region" aria-label={t("timeline")}>
            <table className="w-full min-w-[36rem] border-collapse text-sm [&_thead_th]:bg-surface-muted [&_thead_th]:font-semibold [&_thead_th]:text-ink-muted [&_tbody_tr:hover]:bg-surface-muted [&_td>a]:inline-block [&_td>a]:min-h-[24px]" data-testid="review-timeline">
              <caption className="sr-only">{t("timeline")}</caption>
              <thead><tr>
                <th scope="col" className={cell}>{t("ref")}</th>
                <th scope="col" className={cell}>{t("when")}</th>
                <th scope="col" className={cell}>{t("what")}</th>
                <th scope="col" className={cell}>{t("source")}</th>
              </tr></thead>
              <tbody>
                {visible.map((e) => {
                  const href = sourceHref(e, review.review.incident.id);
                  const label = `${t(`sourceTypes.${e.source.type}`)}${e.source.label && (e.source.type === "change" || e.source.type === "child") ? ` ${e.source.label}` : ""}`;
                  return (
                    <tr key={e.ref} id={`entry-${e.ref}`}>
                      <td className={`${cell} font-mono`} dir="ltr">{e.ref}</td>
                      <td className={cell}>{formatDateTime(new Date(e.at), display)}</td>
                      <td className={cell}><EntryText entry={e} />{e.note && <span className="block text-sm" dir="auto">{textIn(e.note, lang)}</span>}</td>
                      <td className={cell}>{href ? <Link href={href} className="text-brand underline-offset-4 hover:underline">{label}</Link> : label}</td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {review.mayEdit && <ReviewEditor review={review} csrfToken={session.data.csrfToken} aiAvailable={aiAvailable} />}
      {review.mayApprove && <ReviewApproval review={review} csrfToken={session.data.csrfToken} />}
      {review.mayRaise && <ReviewActions review={review} groups={activeGroups} csrfToken={session.data.csrfToken} />}
    </article>
  );
}
