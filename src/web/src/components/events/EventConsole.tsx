"use client";

import { useCallback, useId, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { primaryButton, smallButton } from "@/components/directory/common";
import { fieldInput } from "@/components/forms/ui";
import { Link } from "@/i18n/navigation";
import { ApiError, getJson, postJson } from "@/lib/client-api";
import { textOf } from "@/lib/directory";
import type { AlertGroup, AlertGroupDetail, AlertGroupPage } from "@/lib/events";
import { formatDateTime, type DateDisplayOptions } from "@/lib/format";
import { useLive } from "@/lib/live";
import type { Locale } from "@/i18n/routing";
import { AlertTable, SeverityBadge } from "./common";

/**
 * The event console (module 22, task N1; events.read): groups of related alerts, most recently
 * active first, with their root item, the rule that matched and the incident; acknowledge with a
 * note. The list follows live updates (B4's channel, `eventsChanged`).
 */
export function EventConsole({ initial, query, csrfToken, display, openGroup }: {
  initial: AlertGroupPage;
  query: string;
  csrfToken: string;
  display: DateDisplayOptions;
  openGroup?: string | null;
}) {
  const t = useTranslations("events.console");
  const [page, setPage] = useState(initial);
  const [announcement, setAnnouncement] = useState("");
  const reload = useCallback(async () => {
    try {
      const next = await getJson<AlertGroupPage>(`/v1/alert-groups?${query}`);
      setPage(next);
      setAnnouncement(t("updated", { count: next.totalCount }));
    } catch {
      // The next live message tries again.
    }
  }, [query, t]);
  const live = useLive(csrfToken, { eventsChanged: () => void reload() });

  return (
    <div className="space-y-4" data-testid="event-console">
      <p className="text-sm text-ink-muted">{live === "offline" ? t("notLive") : t("live")}</p>
      <p role="status" aria-live="polite" className="sr-only">{announcement}</p>
      {page.items.length === 0 && <p>{t("empty")}</p>}
      <ul className="space-y-3">
        {page.items.map((group) => (
          <li key={group.id}>
            <GroupCard group={group} csrfToken={csrfToken} display={display} startOpen={group.id === openGroup}
              onChanged={(changed) => setPage({ ...page, items: page.items.map((g) => (g.id === changed.id ? changed : g)) })} />
          </li>
        ))}
      </ul>
    </div>
  );
}

function GroupCard({ group, csrfToken, display, startOpen, onChanged }: {
  group: AlertGroup;
  csrfToken: string;
  display: DateDisplayOptions;
  startOpen: boolean;
  onChanged: (group: AlertGroup) => void;
}) {
  const t = useTranslations("events.console");
  const tStates = useTranslations("events.groupStates");
  const tOutcomes = useTranslations("events.outcomes");
  const locale = useLocale() as Locale;
  const id = useId();
  const [detail, setDetail] = useState<AlertGroupDetail | null>(null);
  const [open, setOpen] = useState(false);
  const [failed, setFailed] = useState(false);
  const [note, setNote] = useState("");
  const [ackError, setAckError] = useState<string | null>(null);

  const toggle = useCallback(async () => {
    if (open) {
      setOpen(false);
      return;
    }
    setOpen(true);
    try {
      setDetail(await getJson<AlertGroupDetail>(`/v1/alert-groups/${group.id}`));
      setFailed(false);
    } catch {
      setFailed(true);
    }
  }, [group.id, open]);

  const [started, setStarted] = useState(false);
  if (startOpen && !started) {
    setStarted(true);
    void toggle();
  }

  async function acknowledge() {
    setAckError(null);
    if (!note.trim()) {
      setAckError(t("noteRequired"));
      return;
    }
    try {
      onChanged(await postJson<AlertGroup>(`/v1/alert-groups/${group.id}/acknowledge`, { note: note.trim() }, csrfToken, { "If-Match": group.etag }));
      setNote("");
    } catch (error) {
      setAckError(error instanceof ApiError && error.status === 412 ? t("changed") : t("ackFailed"));
    }
  }

  return (
    <article aria-labelledby={`${id}-title`} className="space-y-2 rounded-md border border-line p-4" data-testid="alert-group">
      <div className="flex flex-wrap items-start justify-between gap-2">
        <h2 id={`${id}-title`} className="text-lg font-semibold" dir="auto">{group.title}</h2>
        <SeverityBadge severity={group.severity} />
      </div>
      <dl className="grid gap-x-4 gap-y-1 text-sm sm:grid-cols-2">
        <div><dt className="inline font-semibold">{t("state")}: </dt><dd className="inline">{tStates(group.state)}</dd></div>
        <div><dt className="inline font-semibold">{t("outcome")}: </dt><dd className="inline">{tOutcomes(group.outcome)}</dd></div>
        <div>
          <dt className="inline font-semibold">{t("root")}: </dt>
          <dd className="inline">
            {group.root ? <Link href={`/cmdb/${group.root.id}`} className="text-brand underline"><bdi dir="ltr">{group.root.number}</bdi> <bdi>{group.root.name}</bdi></Link>
              : group.host ? <bdi dir="ltr">{group.host}</bdi> : t("noItem")}
          </dd>
        </div>
        <div><dt className="inline font-semibold">{t("rule")}: </dt><dd className="inline">{group.rule ? textOf(group.rule.name, locale) : t("noRule")}</dd></div>
        <div>
          <dt className="inline font-semibold">{t("incident")}: </dt>
          <dd className="inline">
            {group.ticket ? <Link href={`/incidents/${group.ticket.id}`} className="text-brand underline"><bdi dir="ltr">{group.ticket.number}</bdi></Link> : t("noIncident")}
          </dd>
        </div>
        <div><dt className="inline font-semibold">{t("alerts")}: </dt><dd className="inline">{t("alertCounts", { open: group.openCount, total: group.alertCount })}</dd></div>
        <div><dt className="inline font-semibold">{t("sources")}: </dt><dd className="inline"><bdi>{group.sources.join(", ")}</bdi></dd></div>
        <div><dt className="inline font-semibold">{t("lastAlert")}: </dt><dd className="inline">{formatDateTime(new Date(group.lastAlertAt), display)}</dd></div>
        {(group.windows ?? []).length > 0 && (
          <div className="sm:col-span-2">
            <dt className="inline font-semibold">{t("windows")}: </dt>
            <dd className="inline">
              {(group.windows ?? []).map((w, i) => (
                <span key={`${w.id ?? w.changeId}-${i}`}>
                  {i > 0 && ", "}
                  {w.changeId ? <Link href={`/changes/${w.changeId}`} className="text-brand underline"><bdi dir="ltr">{w.changeNumber}</bdi></Link> : <bdi>{w.title}</bdi>}
                </span>
              ))}
            </dd>
          </div>
        )}
      </dl>
      {group.acknowledged && (
        <p className="text-sm">{t("acknowledgedBy", { who: group.acknowledged.by ?? t("someone"), when: formatDateTime(new Date(group.acknowledged.at), display) })}{" "}
          <q dir="auto">{group.acknowledged.note}</q></p>
      )}
      <div className="flex flex-wrap gap-2">
        <button type="button" className={smallButton} aria-expanded={open} aria-controls={`${id}-alerts`} onClick={() => void toggle()}>
          {open ? t("hideAlerts") : t("showAlerts")}
        </button>
      </div>
      {group.state === "Open" && (
        <div className="space-y-1">
          <label className="block space-y-1">
            <span className="block text-sm font-semibold">{t("note")}</span>
            <input className={`${fieldInput} max-w-xl`} value={note} maxLength={1000} onChange={(e) => setNote(e.target.value)} dir="auto" />
          </label>
          <button type="button" className={primaryButton} onClick={() => void acknowledge()}>{t("acknowledge")}</button>
          {ackError && <p role="alert" className="text-bad">{ackError}</p>}
        </div>
      )}
      <div id={`${id}-alerts`} hidden={!open}>
        {failed && <p role="alert">{t("detailFailed")}</p>}
        {detail && <AlertTable alerts={detail.alerts} display={display} caption={t("alertsOf", { title: group.title })} />}
      </div>
    </article>
  );
}
