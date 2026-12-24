"use client";

import { ClientChip } from "@/components/clients/ClientChip";
import { useId, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { inputClass, primaryButton, SaveStatusLine, secondaryButton, smallButton, useSaver } from "@/components/directory/common";
import { Link } from "@/i18n/navigation";
import type { Locale } from "@/i18n/routing";
import { postJson, putJson } from "@/lib/client-api";
import { textOf } from "@/lib/directory";
import { formatDateTime, type DateDisplayOptions } from "@/lib/format";
import {
  componentStatuses, incidentStates, maintenanceStates, statusTone,
  type ComponentStatus, type StatusComponent, type StatusIncident, type StatusIncidentKind, type StatusIncidentState,
} from "@/lib/status-page";

/** A `datetime-local` value (the browser's local time) as an ISO instant. */
function iso(local: string): string | null {
  return local ? new Date(local).toISOString() : null;
}

/** Components with their published status and Zelvo's suggestion (decision 7: a person publishes it). */
function Components({ initial, csrfToken, display }: { initial: StatusComponent[]; csrfToken: string; display: DateDisplayOptions }) {
  const t = useTranslations("statusPage.admin");
  const tStatus = useTranslations("statusPage.statuses");
  const locale = useLocale() as Locale;
  const id = useId();
  const { status, run } = useSaver();
  const [components, setComponents] = useState(initial);

  const replace = (saved: StatusComponent) => setComponents((list) => list.map((c) => (c.id === saved.id ? saved : c)));

  return (
    <section aria-labelledby={`${id}-heading`} className="space-y-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 id={`${id}-heading`} className="text-xl font-bold">{t("componentsHeading")}</h2>
        <button type="button" className={secondaryButton} onClick={async () => {
          const fresh = await run(() => postJson<StatusComponent[]>("/v1/status-page/refresh", {}, csrfToken));
          if (fresh) setComponents(fresh);
        }}>{t("refresh")}</button>
      </div>
      {components.length === 0 ? <p>{t("noComponents")}</p> : (
        <ul className="space-y-3">
          {components.map((c) => (
            <li key={c.id} className="space-y-2 rounded-card border border-line p-(--space-card) bg-surface shadow-card" data-testid="status-admin-component">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <p className="font-semibold"><bdi dir="auto">{textOf(c.name, locale)}</bdi> <span className="text-sm text-ink-muted"><bdi dir="ltr" className="whitespace-nowrap">{c.itemNumber}</bdi></span></p>
                <span className={`rounded border px-2 text-sm font-semibold ${statusTone(c.status)}`}>{tStatus(c.status)}</span>
              </div>
              <p className="text-sm text-ink-muted">{t("since", { date: formatDateTime(new Date(c.statusChangedAt), display) })}</p>
              {c.suggestion && (
                <div className="space-y-2 rounded-control border border-warn p-2" data-testid="status-suggestion">
                  <p>
                    {t("suggestion", { status: tStatus(c.suggestion.status) })}
                    {c.suggestion.ticketId && (
                      <> {" "}<Link href={`/incidents/${c.suggestion.ticketId}`} className="text-brand underline"><bdi dir="ltr" className="whitespace-nowrap">{c.suggestion.ticketNumber}</bdi></Link></>
                    )}
                  </p>
                  <div className="flex flex-wrap gap-2">
                    <button type="button" className={smallButton} onClick={async () => {
                      const saved = await run(() => postJson<StatusComponent>(`/v1/status-page/components/${c.id}/suggestion`, { accept: true }, csrfToken));
                      if (saved) replace(saved);
                    }}>{t("accept")}</button>
                    <button type="button" className={smallButton} onClick={async () => {
                      const saved = await run(() => postJson<StatusComponent>(`/v1/status-page/components/${c.id}/suggestion`, { accept: false }, csrfToken));
                      if (saved) replace(saved);
                    }}>{t("dismiss")}</button>
                  </div>
                </div>
              )}
              <div className="flex flex-wrap items-end gap-2">
                <label className="space-y-1 text-sm">
                  <span className="block">{t("publish")}</span>
                  <select className={inputClass} value={c.status} aria-describedby={`${id}-${c.id}-hint`} onChange={async (e) => {
                    const saved = await run(() => putJson<StatusComponent>(`/v1/status-page/components/${c.id}/status`, { status: e.target.value }, csrfToken, { "If-Match": c.etag }));
                    if (saved) replace(saved);
                  }}>
                    {componentStatuses.map((s) => <option key={s} value={s}>{tStatus(s)}</option>)}
                  </select>
                </label>
                <span id={`${id}-${c.id}-hint`} className="text-sm text-ink-muted">{t("publishHint")}</span>
              </div>
            </li>
          ))}
        </ul>
      )}
      <SaveStatusLine status={status} />
    </section>
  );
}

/** One notice with its updates and the form for the next one. */
function NoticeCard({ notice: initial, csrfToken, display }: { notice: StatusIncident; csrfToken: string; display: DateDisplayOptions }) {
  const t = useTranslations("statusPage.admin");
  const tStates = useTranslations("statusPage.states");
  const tStatus = useTranslations("statusPage.statuses");
  const locale = useLocale() as Locale;
  const id = useId();
  const { status, run } = useSaver();
  const [notice, setNotice] = useState(initial);
  const [state, setState] = useState<StatusIncidentState>(initial.state);
  const [en, setEn] = useState("");
  const [ar, setAr] = useState("");
  const states = notice.kind === "Maintenance" ? maintenanceStates : incidentStates;
  return (
    <li className="space-y-2 rounded-card border border-line p-(--space-card) bg-surface shadow-card" data-testid="status-admin-notice">
      <p className="font-semibold"><bdi dir="auto">{textOf(notice.title, locale)}</bdi> <ClientChip kind="status-incident" id={notice.id} /></p>
      <p className="text-sm">
        <span className={`me-2 rounded border px-1 ${statusTone(notice.impact)}`}>{tStates(notice.state)}</span>
        {notice.kind === "Incident" && <>{tStatus(notice.impact)} · </>}
        {notice.components.map((c) => textOf(c.name, locale)).join(locale === "ar" ? "، " : ", ")}
        {notice.ticketId && <> · <Link href={`/incidents/${notice.ticketId}`} className="text-brand underline"><bdi dir="ltr" className="whitespace-nowrap">{notice.ticketNumber}</bdi></Link></>}
      </p>
      <details>
        <summary className="cursor-pointer text-sm font-semibold text-brand">{t("updates", { count: notice.updates.length })}</summary>
        <ol className="mt-2 space-y-2 border-s-2 border-line ps-3">
          {notice.updates.map((u) => (
            <li key={u.id} className="text-sm">
              <p className="font-semibold">{tStates(u.state)} · {formatDateTime(new Date(u.postedAt), display)}{u.postedBy ? ` · ${u.postedBy}` : ""}{u.fromMajorIncident ? ` · ${t("fromMajor")}` : ""}</p>
              <p className="whitespace-pre-wrap" dir="auto">{textOf(u.body, locale)}</p>
            </li>
          ))}
        </ol>
      </details>
      {notice.resolvedAt === null && (
        <form className="space-y-2" onSubmit={async (e) => {
          e.preventDefault();
          const saved = await run(() => postJson<StatusIncident>(`/v1/status-incidents/${notice.id}/updates`, { state, body: { en: en.trim() || null, ar: ar.trim() || null } }, csrfToken));
          if (saved) {
            setNotice(saved);
            setEn("");
            setAr("");
          }
        }}>
          <label className="block space-y-1 text-sm">
            <span className="block font-semibold">{t("state")}</span>
            <select className={inputClass} value={state} onChange={(e) => setState(e.target.value as StatusIncidentState)}>
              {states.map((s) => <option key={s} value={s}>{tStates(s)}</option>)}
            </select>
          </label>
          <div className="grid gap-2 sm:grid-cols-2">
            <label className="block space-y-1 text-sm">
              <span className="block font-semibold">{t("bodyEn")}</span>
              <textarea id={`${id}-en`} className={inputClass} rows={2} lang="en" dir="ltr" maxLength={4000} value={en} onChange={(e) => setEn(e.target.value)} />
            </label>
            <label className="block space-y-1 text-sm">
              <span className="block font-semibold">{t("bodyAr")}</span>
              <textarea id={`${id}-ar`} className={inputClass} rows={2} lang="ar" dir="rtl" maxLength={4000} value={ar} onChange={(e) => setAr(e.target.value)} />
            </label>
          </div>
          <button type="submit" className={smallButton}>{t("postUpdate")}</button>
          <SaveStatusLine status={status} />
        </form>
      )}
    </li>
  );
}

/** A new status incident or maintenance notice (from a major incident when `ticket` is given). */
function NewNotice({ components, ticket, csrfToken, onCreated }: {
  components: StatusComponent[];
  ticket: { id: string; number: string } | null;
  csrfToken: string;
  onCreated: (notice: StatusIncident) => void;
}) {
  const t = useTranslations("statusPage.admin");
  const tStatus = useTranslations("statusPage.statuses");
  const locale = useLocale() as Locale;
  const id = useId();
  const { status, run } = useSaver();
  const [kind, setKind] = useState<StatusIncidentKind>("Incident");
  const [title, setTitle] = useState({ en: "", ar: "" });
  const [body, setBody] = useState({ en: "", ar: "" });
  const [impact, setImpact] = useState<ComponentStatus>("PartialOutage");
  const [chosen, setChosen] = useState<string[]>([]);
  const [start, setStart] = useState("");
  const [end, setEnd] = useState("");

  return (
    <form className="space-y-3 rounded-card border border-line p-(--space-card) bg-surface shadow-card" data-testid="new-status-notice" onSubmit={async (e) => {
      e.preventDefault();
      const created = await run(() => postJson<StatusIncident>("/v1/status-incidents", {
        kind,
        title: { en: title.en.trim() || null, ar: title.ar.trim() || null },
        body: { en: body.en.trim() || null, ar: body.ar.trim() || null },
        impact: kind === "Incident" ? impact : undefined,
        componentIds: chosen.length > 0 || !ticket ? chosen : undefined,
        ticketId: ticket?.id,
        scheduledStart: kind === "Maintenance" ? iso(start) : undefined,
        scheduledEnd: kind === "Maintenance" ? iso(end) : undefined,
      }, csrfToken));
      if (created) {
        onCreated(created);
        setTitle({ en: "", ar: "" });
        setBody({ en: "", ar: "" });
        setChosen([]);
      }
    }}>
      <h3 className="text-lg font-semibold">{ticket ? t("newFromMajor", { number: ticket.number }) : t("newHeading")}</h3>
      {!ticket && (
        <fieldset className="space-y-1">
          <legend className="font-semibold">{t("kind")}</legend>
          {(["Incident", "Maintenance"] as const).map((k) => (
            <label key={k} className="me-4 inline-flex items-center gap-2">
              <input type="radio" name={`${id}-kind`} checked={kind === k} onChange={() => setKind(k)} />{t(`kinds.${k}`)}
            </label>
          ))}
        </fieldset>
      )}
      <div className="grid gap-2 sm:grid-cols-2">
        <label className="block space-y-1 text-sm"><span className="block font-semibold">{t("titleEn")}</span>
          <input className={inputClass} lang="en" dir="ltr" maxLength={200} value={title.en} onChange={(e) => setTitle({ ...title, en: e.target.value })} /></label>
        <label className="block space-y-1 text-sm"><span className="block font-semibold">{t("titleAr")}</span>
          <input className={inputClass} lang="ar" dir="rtl" maxLength={200} value={title.ar} onChange={(e) => setTitle({ ...title, ar: e.target.value })} /></label>
        <label className="block space-y-1 text-sm"><span className="block font-semibold">{t("bodyEn")}</span>
          <textarea className={inputClass} rows={2} lang="en" dir="ltr" maxLength={4000} value={body.en} onChange={(e) => setBody({ ...body, en: e.target.value })} /></label>
        <label className="block space-y-1 text-sm"><span className="block font-semibold">{t("bodyAr")}</span>
          <textarea className={inputClass} rows={2} lang="ar" dir="rtl" maxLength={4000} value={body.ar} onChange={(e) => setBody({ ...body, ar: e.target.value })} /></label>
      </div>
      {kind === "Incident" ? (
        <label className="block space-y-1 text-sm"><span className="block font-semibold">{t("impact")}</span>
          <select className={inputClass} value={impact} onChange={(e) => setImpact(e.target.value as ComponentStatus)}>
            {(["Degraded", "PartialOutage", "MajorOutage"] as const).map((s) => <option key={s} value={s}>{tStatus(s)}</option>)}
          </select></label>
      ) : (
        <div className="grid gap-2 sm:grid-cols-2">
          <label className="block space-y-1 text-sm"><span className="block font-semibold">{t("start")}</span>
            <input type="datetime-local" className={inputClass} value={start} onChange={(e) => setStart(e.target.value)} /></label>
          <label className="block space-y-1 text-sm"><span className="block font-semibold">{t("end")}</span>
            <input type="datetime-local" className={inputClass} value={end} onChange={(e) => setEnd(e.target.value)} /></label>
        </div>
      )}
      <fieldset className="space-y-1">
        <legend className="font-semibold">{t("components")}</legend>
        {ticket && <p className="text-sm text-ink-muted">{t("componentsFromMajor")}</p>}
        {components.map((c) => (
          <label key={c.id} className="flex items-center gap-2">
            <input type="checkbox" checked={chosen.includes(c.id)} onChange={(e) => setChosen(e.target.checked ? [...chosen, c.id] : chosen.filter((x) => x !== c.id))} />
            <bdi dir="auto">{textOf(c.name, locale)}</bdi>
          </label>
        ))}
      </fieldset>
      <button type="submit" className={primaryButton}>{t("post")}</button>
      <SaveStatusLine status={status} />
    </form>
  );
}

/**
 * The status page for staff (module 26, task N3; `statuspage.manage`): components with their
 * published status and Zelvo's suggestions, the open notices with their updates, and a new status
 * incident or maintenance notice, from a major incident when one is named.
 */
export function StatusPageAdmin({ components, notices: initial, ticket, csrfToken, display }: {
  components: StatusComponent[];
  notices: StatusIncident[];
  ticket: { id: string; number: string } | null;
  csrfToken: string;
  display: DateDisplayOptions;
}) {
  const t = useTranslations("statusPage.admin");
  const [notices, setNotices] = useState(initial);
  return (
    <div className="space-y-8" data-testid="status-page-admin">
      <Components initial={components} csrfToken={csrfToken} display={display} />
      <section aria-labelledby="notices-heading" className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card">
        <h2 id="notices-heading" className="text-lg font-semibold">{t("noticesHeading")}</h2>
        {notices.length === 0 ? <p>{t("noNotices")}</p> : (
          <ul className="space-y-3">{notices.map((n) => <NoticeCard key={n.id} notice={n} csrfToken={csrfToken} display={display} />)}</ul>
        )}
        <NewNotice components={components} ticket={ticket} csrfToken={csrfToken} onCreated={(n) => setNotices([n, ...notices])} />
      </section>
    </div>
  );
}
