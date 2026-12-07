"use client";

import { useEffect, useState } from "react";
import { useTranslations } from "next-intl";
import { cellClass, tableClass } from "@/components/directory/common";
import { Link } from "@/i18n/navigation";
import { getJson } from "@/lib/client-api";
import { severityClass, type Alert, type AlertGroupDetail, type AlertSeverity } from "@/lib/events";
import { formatDateTime, type DateDisplayOptions } from "@/lib/format";

/** An alert's or group's severity: the word in a bordered badge (colour is never the only sign). */
export function SeverityBadge({ severity }: { severity: AlertSeverity }) {
  const t = useTranslations("events.severities");
  return <span className={`inline-block rounded border px-2 py-0.5 text-sm font-semibold ${severityClass(severity)}`} data-severity={severity}>{t(severity)}</span>;
}

/** Alerts of a group: summary, source, item, state, counts and times. Scrolls sideways in its own box on small screens. */
export function AlertTable({ alerts, display, caption }: { alerts: Alert[]; display: DateDisplayOptions; caption: string }) {
  const t = useTranslations("events.alerts");
  const tStates = useTranslations("events.alertStates");
  return (
    <div className="max-w-full overflow-x-auto" tabIndex={0} role="region" aria-label={caption}>
      <table className={tableClass}>
        <caption className="px-3 py-2 text-start font-semibold">{caption}</caption>
        <thead>
          <tr>
            <th scope="col" className={cellClass}>{t("summary")}</th>
            <th scope="col" className={cellClass}>{t("severity")}</th>
            <th scope="col" className={cellClass}>{t("state")}</th>
            <th scope="col" className={cellClass}>{t("item")}</th>
            <th scope="col" className={cellClass}>{t("source")}</th>
            <th scope="col" className={cellClass}>{t("count")}</th>
            <th scope="col" className={cellClass}>{t("last")}</th>
          </tr>
        </thead>
        <tbody>
          {alerts.map((a) => (
            <tr key={a.id} data-testid="alert-row">
              <td className={cellClass}><bdi dir="auto">{a.summary}</bdi></td>
              <td className={cellClass}><SeverityBadge severity={a.severity} /></td>
              <td className={cellClass}>
                {tStates(a.state)}
                {a.suppressedBy && (
                  <span className="block text-sm">
                    {a.suppressedBy.changeId
                      ? <Link href={`/changes/${a.suppressedBy.changeId}`} className="text-brand underline"><bdi dir="ltr" className="whitespace-nowrap">{a.suppressedBy.changeNumber}</bdi></Link>
                      : <bdi>{a.suppressedBy.title}</bdi>}
                  </span>
                )}
              </td>
              <td className={cellClass}>
                {a.item ? <Link href={`/cmdb/${a.item.id}`} className="text-brand underline"><bdi dir="ltr" className="whitespace-nowrap">{a.item.number}</bdi> <bdi>{a.item.name}</bdi></Link>
                  : <span>{a.host ? <bdi dir="ltr">{a.host}</bdi> : null} <span className="text-sm text-ink-muted">({t(`ciMatch.${a.ciMatch}`)})</span></span>}
              </td>
              <td className={cellClass}><bdi>{a.sourceName}</bdi></td>
              <td className={cellClass}>{a.flapCount > 0 ? t("countFlapping", { count: a.count, flaps: a.flapCount }) : a.count}</td>
              <td className={cellClass}>{formatDateTime(new Date(a.lastSeenAt), display)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/** The alerts of an incident (task N1), on the staff incident page and in the workspace (events.read). */
export function IncidentAlerts({ incidentId, display }: { incidentId: string; display: DateDisplayOptions }) {
  const t = useTranslations("events.incidentPanel");
  const [groups, setGroups] = useState<AlertGroupDetail[] | null>(null);
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    let live = true;
    getJson<AlertGroupDetail[]>(`/v1/incidents/${incidentId}/alerts`)
      .then((list) => live && setGroups(list))
      .catch(() => live && setFailed(true));
    return () => {
      live = false;
    };
  }, [incidentId]);

  if (failed || !groups || groups.length === 0) return null;
  return (
    <section aria-labelledby={`alerts-${incidentId}`} className="space-y-3 rounded-card border border-line p-(--space-card) bg-surface shadow-card" data-testid="incident-alerts">
      <h2 id={`alerts-${incidentId}`} className="text-lg font-semibold">{t("title")}</h2>
      {groups.map((g) => (
        <div key={g.group.id} className="space-y-1">
          <p><Link href={`/events?group=${g.group.id}`} className="text-brand underline">{t("group", { title: g.group.title })}</Link></p>
          <AlertTable alerts={g.alerts} display={display} caption={t("alertsOf", { title: g.group.title })} />
        </div>
      ))}
    </section>
  );
}
