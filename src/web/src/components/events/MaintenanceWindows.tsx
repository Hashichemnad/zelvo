"use client";

import { ClientChip } from "@/components/clients/ClientChip";
import { useId, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { BilingualInputs, dangerButton, primaryButton, SaveStatusLine, secondaryButton, smallButton, useSaver } from "@/components/directory/common";
import { fieldInput } from "@/components/forms/ui";
import { Link } from "@/i18n/navigation";
import { deleteRequest, getJson, postJson, putJson } from "@/lib/client-api";
import type { CiPage } from "@/lib/cmdb";
import { textOf } from "@/lib/directory";
import type { EventItem, MaintenanceWindow } from "@/lib/events";
import { formatDateTime, type DateDisplayOptions } from "@/lib/format";
import type { Locale } from "@/i18n/routing";

interface Draft {
  title: { en: string; ar: string };
  reason: string;
  startsAt: string;
  endsAt: string;
  items: EventItem[];
  classIds: string[];
}

/** A `datetime-local` value (local time of the browser) of an ISO instant. */
function local(iso: string | null): string {
  if (!iso) return "";
  const d = new Date(iso);
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

/** One maintenance window's line: title (or change), period, items. */
export function MaintenanceWindowLine({ window, display }: { window: MaintenanceWindow; display: DateDisplayOptions }) {
  const t = useTranslations("events.maintenance");
  const locale = useLocale() as Locale;
  return (
    <>
      <span className="font-semibold">
        {window.changeId
          ? <Link href={`/changes/${window.changeId}`} className="text-brand underline"><bdi dir="ltr" className="whitespace-nowrap">{window.changeNumber}</bdi> <bdi dir="auto">{textOf(window.title, locale)}</bdi></Link>
          : <bdi dir="auto">{textOf(window.title, locale)}</bdi>}
      </span>{" "}
      <span>{formatDateTime(new Date(window.startsAt), display)} – {window.endsAt ? formatDateTime(new Date(window.endsAt), display) : t("untilImplemented")}</span>
      {window.active && <span className="ms-2 rounded border border-warn px-1 text-sm text-warn">{t("inForce")}</span>}
      {window.items.length > 0 && (
        <span className="block text-sm text-ink-muted">{window.items.map((i) => `${i.number} ${i.name}`).join(", ")}</span>
      )}
    </>
  );
}

/**
 * Maintenance windows (module 22, task N2): the windows in force and planned, from changes and
 * added by hand; holders of events.manage or changes.manage add, change and remove manual ones.
 * Alerts on the items they cover are kept as Suppressed, without incidents or notifications.
 */
export function MaintenanceWindows({ initial, classes, canManage, csrfToken, display }: {
  initial: MaintenanceWindow[];
  classes: { id: string; path: { en: string | null; ar: string | null } }[];
  canManage: boolean;
  csrfToken: string;
  display: DateDisplayOptions;
}) {
  const t = useTranslations("events.maintenance");
  const { status, run } = useSaver();
  const [windows, setWindows] = useState(initial);
  const [editing, setEditing] = useState<string | "new" | null>(null);

  async function remove(window: MaintenanceWindow) {
    const removed = await run(async () => {
      await deleteRequest(`/v1/maintenance-windows/${window.id}`, csrfToken);
      return true;
    });
    if (removed) setWindows(windows.filter((w) => w.id !== window.id));
  }

  const blank: Draft = { title: { en: "", ar: "" }, reason: "", startsAt: "", endsAt: "", items: [], classIds: [] };

  return (
    <div className="space-y-4" data-testid="maintenance-windows">
      {windows.length === 0 && <p>{t("empty")}</p>}
      <ul className="space-y-3">
        {windows.map((w) => (
          <li key={w.id ?? `change-${w.changeId}`} className="space-y-2 rounded-card border border-line p-(--space-card) bg-surface shadow-card" data-testid="maintenance-window">
            <MaintenanceWindowLine window={w} display={display} />
{w.id && !w.changeId && <ClientChip kind="maintenance-window" id={w.id} />}
            {w.reason && <p className="text-sm" dir="auto">{w.reason}</p>}
            {w.changeId === null && canManage && w.id && (
              <div className="flex flex-wrap gap-2">
                <button type="button" className={smallButton} onClick={() => setEditing(editing === w.id ? null : w.id)} aria-expanded={editing === w.id}>{t("edit")}</button>
                <button type="button" className={`${dangerButton} px-2 py-1 text-sm`} onClick={() => void remove(w)}>{t("remove")}</button>
              </div>
            )}
            {editing === w.id && w.id && (
              <WindowForm classes={classes} initial={{
                title: { en: w.title.en ?? "", ar: w.title.ar ?? "" }, reason: w.reason ?? "", startsAt: local(w.startsAt), endsAt: local(w.endsAt), items: w.items, classIds: w.classIds,
              }} onCancel={() => setEditing(null)} save={async (body) => {
                const saved = await run(() => putJson<MaintenanceWindow>(`/v1/maintenance-windows/${w.id}`, body, csrfToken, { "If-Match": w.etag ?? "" }));
                if (saved) {
                  setWindows(windows.map((x) => (x.id === saved.id ? saved : x)));
                  setEditing(null);
                }
              }} />
            )}
          </li>
        ))}
      </ul>
      <SaveStatusLine status={status} />
      {canManage && (editing === "new" ? (
        <WindowForm classes={classes} initial={blank} onCancel={() => setEditing(null)} save={async (body) => {
          const saved = await run(() => postJson<MaintenanceWindow>("/v1/maintenance-windows", body, csrfToken));
          if (saved) {
            setWindows([...windows, saved]);
            setEditing(null);
          }
        }} />
      ) : (
        <button type="button" className={primaryButton} onClick={() => setEditing("new")}>{t("add")}</button>
      ))}
    </div>
  );
}

function WindowForm({ initial, classes, save, onCancel }: {
  initial: Draft;
  classes: { id: string; path: { en: string | null; ar: string | null } }[];
  save: (body: unknown) => Promise<void>;
  onCancel: () => void;
}) {
  const t = useTranslations("events.maintenance");
  const locale = useLocale() as Locale;
  const id = useId();
  const [draft, setDraft] = useState(initial);
  const [query, setQuery] = useState("");
  const [found, setFound] = useState<EventItem[]>([]);
  const [error, setError] = useState<string | null>(null);
  const set = (change: Partial<Draft>) => setDraft({ ...draft, ...change });

  async function search() {
    if (!query.trim()) return;
    try {
      const page = await getJson<CiPage>(`/v1/cmdb/items?${new URLSearchParams({ q: query.trim(), pageSize: "10" })}`);
      setFound(page.items.map((i) => ({ id: i.id, number: i.number, name: i.name })));
    } catch {
      setFound([]);
    }
  }

  return (
    <form className="space-y-3 rounded-card border border-line p-(--space-card) bg-surface shadow-card" aria-labelledby={`${id}-heading`} noValidate onSubmit={(e) => {
      e.preventDefault();
      setError(null);
      if (!draft.startsAt || !draft.endsAt || new Date(draft.endsAt) <= new Date(draft.startsAt)) {
        setError(t("periodInvalid"));
        return;
      }
      if (draft.items.length + draft.classIds.length === 0) {
        setError(t("targetsRequired"));
        return;
      }
      void save({
        title: { en: draft.title.en || null, ar: draft.title.ar || null }, reason: draft.reason || null,
        startsAt: new Date(draft.startsAt).toISOString(), endsAt: new Date(draft.endsAt).toISOString(),
        configurationItemIds: draft.items.map((i) => i.id), classIds: draft.classIds,
      });
    }}>
      <h3 id={`${id}-heading`} className="text-lg font-semibold">{initial.title.en || initial.title.ar ? t("edit") : t("add")}</h3>
      <BilingualInputs id={`${id}-title`} label={t("name")} en={draft.title.en} ar={draft.title.ar} maxLength={150} onChange={(title) => set({ title })} />
      <label className="block space-y-1">
        <span className="block font-semibold">{t("reason")}</span>
        <textarea className={fieldInput} dir="auto" rows={2} maxLength={1000} value={draft.reason} onChange={(e) => set({ reason: e.target.value })} />
      </label>
      <div className="grid gap-3 sm:grid-cols-2">
        <label className="block space-y-1">
          <span className="block font-semibold">{t("startsAt")}</span>
          <input type="datetime-local" dir="ltr" className={fieldInput} value={draft.startsAt} onChange={(e) => set({ startsAt: e.target.value })} />
        </label>
        <label className="block space-y-1">
          <span className="block font-semibold">{t("endsAt")}</span>
          <input type="datetime-local" dir="ltr" className={fieldInput} value={draft.endsAt} onChange={(e) => set({ endsAt: e.target.value })} />
        </label>
      </div>
      <fieldset className="space-y-2">
        <legend className="font-semibold">{t("items")}</legend>
        <p className="text-sm text-ink-muted">{t("itemsHint")}</p>
        <ul className="flex flex-wrap gap-2">
          {draft.items.map((i) => (
            <li key={i.id}>
              <button type="button" className={smallButton} onClick={() => set({ items: draft.items.filter((x) => x.id !== i.id) })}>
                {t("removeItem", { name: `${i.number} ${i.name}` })}
              </button>
            </li>
          ))}
        </ul>
        <div className="flex flex-wrap items-end gap-2">
          <label className="block space-y-1">
            <span className="block text-sm">{t("findItem")}</span>
            <input type="search" className={fieldInput} value={query} onChange={(e) => setQuery(e.target.value)}
              onKeyDown={(e) => { if (e.key === "Enter") { e.preventDefault(); void search(); } }} />
          </label>
          <button type="button" className={secondaryButton} onClick={() => void search()}>{t("search")}</button>
        </div>
        {found.length > 0 && (
          <ul className="space-y-1" aria-label={t("results")}>
            {found.filter((f) => !draft.items.some((i) => i.id === f.id)).map((f) => (
              <li key={f.id}>
                <button type="button" className={smallButton} onClick={() => set({ items: [...draft.items, f] })}>{t("addItem", { name: `${f.number} ${f.name}` })}</button>
              </li>
            ))}
          </ul>
        )}
      </fieldset>
      {classes.length > 0 && (
        <label className="block max-w-md space-y-1">
          <span className="block font-semibold">{t("classes")}</span>
          <select multiple className={`${fieldInput} min-h-24`} value={draft.classIds}
            onChange={(e) => set({ classIds: Array.from(e.target.selectedOptions, (o) => o.value) })}>
            {classes.map((c) => <option key={c.id} value={c.id}>{textOf(c.path, locale)}</option>)}
          </select>
        </label>
      )}
      {error && <p role="alert" className="text-bad">{error}</p>}
      <div className="flex flex-wrap gap-2">
        <button type="submit" className={primaryButton}>{t("save")}</button>
        <button type="button" className={secondaryButton} onClick={onCancel}>{t("cancel")}</button>
      </div>
    </form>
  );
}
