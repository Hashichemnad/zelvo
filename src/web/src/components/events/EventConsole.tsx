"use client";

import { ClientChip } from "@/components/clients/ClientChip";
import { useCallback, useEffect, useId, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { primaryButton } from "@/components/directory/common";
import { DataTable, EmptyState, buttonClass, type Column } from "@/components/ui";
import { fieldInput } from "@/components/forms/ui";
import { RunbookPanel } from "@/components/runbooks/RunbookPanel";
import { Link } from "@/i18n/navigation";
import { ApiError, getJson, postJson } from "@/lib/client-api";
import { textOf } from "@/lib/directory";
import type { AlertGroup, AlertGroupDetail, AlertGroupPage } from "@/lib/events";
import { formatDateTime, type DateDisplayOptions } from "@/lib/format";
import { useLive } from "@/lib/live";
import type { Locale } from "@/i18n/routing";
import { AlertTable, SeverityBadge } from "./common";

/**
 * The event console (module 22, task N1; events.read) on the list pattern (task U2): groups of
 * related alerts, most recently active first, in a data table with their severity, state, root
 * item, the rule that matched and the incident. "Show alerts" opens one group below the table
 * with its alerts and the acknowledgement (with a note). The list follows live updates (B4's
 * channel, `eventsChanged`). The alert group list has no server-side sort.
 */
export function EventConsole({ initial, query, csrfToken, display, openGroup, canRunRunbooks = false }: {
  initial: AlertGroupPage;
  /** Task R1: runbooks may be run for an alert group (runbooks.run). */
  canRunRunbooks?: boolean;
  query: string;
  csrfToken: string;
  display: DateDisplayOptions;
  openGroup?: string | null;
}) {
  const t = useTranslations("events.console");
  const tStates = useTranslations("events.groupStates");
  const tOutcomes = useTranslations("events.outcomes");
  const tAlerts = useTranslations("events.alerts");
  const locale = useLocale() as Locale;
  const id = useId();
  const [page, setPage] = useState(initial);
  const [announcement, setAnnouncement] = useState("");
  const [openId, setOpenId] = useState<string | null>(openGroup && initial.items.some((g) => g.id === openGroup) ? openGroup : null);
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
  const panelId = `${id}-group`;
  const opened = page.items.find((g) => g.id === openId) ?? null;

  const columns: Column<AlertGroup>[] = [
    {
      key: "group", header: t("group"), label: t("group"),
      cell: (group) => (
        <span className="flex min-w-48 flex-col items-start gap-1">
          <span className="font-semibold" dir="auto">{group.title}</span>
<ClientChip kind="alert-group" id={group.id} />
          <button type="button" className={buttonClass("secondary", "sm")} aria-expanded={openId === group.id} aria-controls={panelId}
            onClick={() => setOpenId(openId === group.id ? null : group.id)}>
            {openId === group.id ? t("hideAlerts") : t("showAlerts")}
          </button>
        </span>
      ),
    },
    { key: "severity", header: tAlerts("severity"), label: tAlerts("severity"), cell: (group) => <SeverityBadge severity={group.severity} /> },
    { key: "state", header: t("state"), label: t("state"), cell: (group) => tStates(group.state) },
    { key: "outcome", header: t("outcome"), label: t("outcome"), hideOnPhone: true, cell: (group) => tOutcomes(group.outcome) },
    {
      key: "root", header: t("root"), label: t("root"),
      cell: (group) => group.root
        ? <Link href={`/cmdb/${group.root.id}`} className="text-brand underline"><bdi dir="ltr" className="whitespace-nowrap">{group.root.number}</bdi> <bdi>{group.root.name}</bdi></Link>
        : group.host ? <bdi dir="ltr">{group.host}</bdi> : <span className="text-ink-muted">{t("noItem")}</span>,
    },
    { key: "rule", header: t("rule"), label: t("rule"), hideOnPhone: true, cell: (group) => (group.rule ? textOf(group.rule.name, locale) : <span className="text-ink-muted">{t("noRule")}</span>) },
    {
      key: "incident", header: t("incident"), label: t("incident"),
      cell: (group) => group.ticket
        ? <Link href={`/incidents/${group.ticket.id}`} className="text-brand underline"><bdi dir="ltr" className="whitespace-nowrap">{group.ticket.number}</bdi></Link>
        : <span className="text-ink-muted">{t("noIncident")}</span>,
    },
    { key: "alerts", header: t("alerts"), label: t("alerts"), cell: (group) => t("alertCounts", { open: group.openCount, total: group.alertCount }) },
    { key: "sources", header: t("sources"), label: t("sources"), hideOnPhone: true, cell: (group) => <bdi>{group.sources.join(", ")}</bdi> },
    { key: "lastAlert", header: t("lastAlert"), label: t("lastAlert"), align: "end", cell: (group) => formatDateTime(new Date(group.lastAlertAt), display) },
  ];

  return (
    <div className="space-y-(--space-gap)" data-testid="event-console">
      <p role="status" aria-live="polite" className="sr-only">{announcement}</p>
      <DataTable id="alert-groups" caption={t("title")} captionHidden columns={columns} rows={page.items} rowKey={(g) => g.id} rowTestId={() => "alert-group"}
        empty={<EmptyState title={t("empty")} />}
        toolbar={<><span>{t("count", { count: page.totalCount })}</span><span aria-hidden="true">·</span><span>{live === "offline" ? t("notLive") : t("live")}</span></>} />
      <div id={panelId}>
        {opened && (
          <GroupPanel key={opened.id} group={opened} csrfToken={csrfToken} display={display} canRunRunbooks={canRunRunbooks}
            onChanged={(changed) => setPage((current) => ({ ...current, items: current.items.map((g) => (g.id === changed.id ? changed : g)) }))} />
        )}
      </div>
    </div>
  );
}

/** One alert group opened below the table: maintenance windows, the acknowledgement and its alerts. */
function GroupPanel({ group, csrfToken, display, canRunRunbooks, onChanged }: {
  group: AlertGroup;
  canRunRunbooks: boolean;
  csrfToken: string;
  display: DateDisplayOptions;
  onChanged: (group: AlertGroup) => void;
}) {
  const t = useTranslations("events.console");
  const tRunbooks = useTranslations("runbooks");
  const id = useId();
  const [detail, setDetail] = useState<AlertGroupDetail | null>(null);
  const [failed, setFailed] = useState(false);
  const [note, setNote] = useState("");
  const [ackError, setAckError] = useState<string | null>(null);

  useEffect(() => {
    let live = true;
    getJson<AlertGroupDetail>(`/v1/alert-groups/${group.id}`)
      .then((d) => {
        if (!live) return;
        setDetail(d);
        setFailed(false);
      })
      .catch(() => live && setFailed(true));
    return () => {
      live = false;
    };
  }, [group.id]);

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
    <section aria-labelledby={`${id}-title`} className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card" data-testid="alert-group-detail">
      <div className="flex flex-wrap items-start justify-between gap-2">
        <h2 id={`${id}-title`} className="text-lg font-semibold" dir="auto">{t("detailHeading", { title: group.title })}</h2>
        <SeverityBadge severity={group.severity} />
      </div>
      {(group.windows ?? []).length > 0 && (
        <p className="text-sm">
          <span className="font-semibold">{t("windows")}: </span>
          {(group.windows ?? []).map((w, i) => (
            <span key={`${w.id ?? w.changeId}-${i}`}>
              {i > 0 && ", "}
              {w.changeId ? <Link href={`/changes/${w.changeId}`} className="text-brand underline"><bdi dir="ltr" className="whitespace-nowrap">{w.changeNumber}</bdi></Link> : <bdi>{w.title}</bdi>}
            </span>
          ))}
        </p>
      )}
      {group.acknowledged && (
        <p className="text-sm">{t("acknowledgedBy", { who: group.acknowledged.by ?? t("someone"), when: formatDateTime(new Date(group.acknowledged.at), display) })}{" "}
          <q dir="auto">{group.acknowledged.note}</q></p>
      )}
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
      {failed && <p role="alert">{t("detailFailed")}</p>}
      {detail && <AlertTable alerts={detail.alerts} display={display} caption={t("alertsOf", { title: group.title })} />}
      {/* Task R1: runbooks for this alert group. */}
      {canRunRunbooks && (
        <details className="space-y-3">
          <summary className="cursor-pointer font-semibold">{tRunbooks("title")}</summary>
          <RunbookPanel target={{ alertGroupId: group.id }} csrfToken={csrfToken} display={display} headingLevel={3} />
        </details>
      )}
    </section>
  );
}
