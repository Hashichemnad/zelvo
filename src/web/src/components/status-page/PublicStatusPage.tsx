import { useTranslations } from "next-intl";
import type { Locale } from "@/i18n/routing";
import { textOf } from "@/lib/directory";
import { formatDateTime, formatLongDate, type DateDisplayOptions } from "@/lib/format";
import { dayFill, daysBetween, statusTone, type PublicStatus, type PublicStatusIncident } from "@/lib/status-page";

/** One notice with its updates, newest first. */
function Notice({ notice, status, locale, display }: { notice: PublicStatusIncident; status: PublicStatus; locale: Locale; display: DateDisplayOptions }) {
  const t = useTranslations("statusPage");
  const names = new Map(status.groups.flatMap((g) => g.components).map((c) => [c.id, textOf(c.name, locale)]));
  return (
    <article id={`notice-${notice.id}`} className="space-y-2 rounded-lg border border-line p-4" data-testid="status-notice" aria-labelledby={`notice-${notice.id}-title`}>
      <h3 id={`notice-${notice.id}-title`} className="text-lg font-semibold">
        <bdi dir="auto">{textOf(notice.title, locale)}</bdi>
      </h3>
      <p className="text-sm">
        <span className={`me-2 rounded border px-1 ${statusTone(notice.impact)}`}>{t(`states.${notice.state}`)}</span>
        {notice.kind === "Maintenance" && notice.scheduledStart && notice.scheduledEnd
          ? t("planned", { from: formatDateTime(new Date(notice.scheduledStart), display), to: formatDateTime(new Date(notice.scheduledEnd), display) })
          : t("since", { date: formatDateTime(new Date(notice.startedAt), display) })}
      </p>
      {notice.componentIds.length > 0 && (
        <p className="text-sm text-ink-muted">{t("affects", { components: notice.componentIds.map((c) => names.get(c) ?? "").filter(Boolean).join(locale === "ar" ? "، " : ", ") })}</p>
      )}
      <ol className="space-y-2 border-s-2 border-line ps-3">
        {notice.updates.map((u) => (
          <li key={u.postedAt}>
            <p className="text-sm font-semibold">
              {t(`states.${u.state}`)} · <time dateTime={u.postedAt}>{formatDateTime(new Date(u.postedAt), display)}</time>
            </p>
            <p className="whitespace-pre-wrap" dir="auto">{textOf(u.body, locale)}</p>
          </li>
        ))}
      </ol>
    </article>
  );
}

/**
 * The public status page (module 26, task N3): the overall status, each component's status by
 * group with its 90 days of history, incidents and maintenance under way, planned maintenance and
 * the notices of the last 90 days. No personal data. Statuses are always written out, never shown
 * by colour alone.
 */
export function PublicStatusPage({ status, locale, display }: { status: PublicStatus; locale: Locale; display: DateDisplayOptions }) {
  const t = useTranslations("statusPage");
  const days = daysBetween(status.historyFrom, status.historyTo);
  return (
    <div className="space-y-8" data-testid="public-status">
      <p className={`rounded-lg border-2 p-4 text-lg font-semibold ${statusTone(status.overall)}`} role="status" data-testid="overall-status">
        {t(`overall.${status.overall}`)}
      </p>
      <p className="text-sm text-ink-muted">{t("updatedAt", { date: formatDateTime(new Date(status.updatedAt), display) })}</p>

      {status.active.length > 0 && (
        <section aria-labelledby="active-heading" className="space-y-3">
          <h2 id="active-heading" className="text-xl font-bold">{t("activeHeading")}</h2>
          {status.active.map((n) => <Notice key={n.id} notice={n} status={status} locale={locale} display={display} />)}
        </section>
      )}

      <section aria-labelledby="components-heading" className="space-y-4">
        <h2 id="components-heading" className="text-xl font-bold">{t("componentsHeading")}</h2>
        {status.groups.length === 0 && <p>{t("noComponents")}</p>}
        {status.groups.map((group, index) => (
          <div key={index} className="space-y-2">
            {group.name && <h3 className="font-semibold text-ink-muted" dir="auto">{textOf(group.name, locale)}</h3>}
            <ul className="divide-y divide-line rounded-lg border border-line">
              {group.components.map((c) => {
                const byDay = new Map(c.days.map((d) => [d.date, d.status]));
                const troubled = c.days.filter((d) => d.status !== "Maintenance" && d.status !== "Operational").length;
                return (
                  <li key={c.id} className="space-y-2 p-3" data-testid="status-component">
                    <div className="flex flex-wrap items-start justify-between gap-2">
                      <div className="min-w-0">
                        <p className="font-semibold" dir="auto">{textOf(c.name, locale)}</p>
                        {textOf(c.description, locale) && <p className="text-sm text-ink-muted" dir="auto">{textOf(c.description, locale)}</p>}
                      </div>
                      <span className={`rounded border px-2 text-sm font-semibold ${statusTone(c.status)}`}>{t(`statuses.${c.status}`)}</span>
                    </div>
                    <div className="flex h-6 w-full min-w-0 gap-px" role="img"
                      aria-label={troubled === 0 ? t("historyNone", { days: days.length }) : t("historySome", { count: troubled, days: days.length })}>
                      {days.map((day) => (
                        <span key={day} aria-hidden="true" className={`min-w-0 flex-1 rounded-sm ${dayFill(byDay.get(day))}`}
                          title={`${formatLongDate(new Date(`${day}T12:00:00Z`), display)}: ${t(`statuses.${byDay.get(day) ?? "Operational"}`)}`} />
                      ))}
                    </div>
                  </li>
                );
              })}
            </ul>
          </div>
        ))}
      </section>

      {status.upcoming.length > 0 && (
        <section aria-labelledby="upcoming-heading" className="space-y-3">
          <h2 id="upcoming-heading" className="text-xl font-bold">{t("upcomingHeading")}</h2>
          {status.upcoming.map((n) => <Notice key={n.id} notice={n} status={status} locale={locale} display={display} />)}
        </section>
      )}

      <section aria-labelledby="history-heading" className="space-y-3">
        <h2 id="history-heading" className="text-xl font-bold">{t("historyHeading")}</h2>
        {status.history.length === 0 ? <p>{t("historyEmpty")}</p> : status.history.map((n) => <Notice key={n.id} notice={n} status={status} locale={locale} display={display} />)}
      </section>
    </div>
  );
}
