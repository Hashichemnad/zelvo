"use client";

import { ClientChip } from "@/components/clients/ClientChip";
import { useId, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { BilingualInputs, dangerButton, inputClass, primaryButton, SaveStatusLine, smallButton, useSaver } from "@/components/directory/common";
import type { Locale } from "@/i18n/routing";
import { deleteRequest, postJson, putJson } from "@/lib/client-api";
import { textOf } from "@/lib/directory";
import type { StatusComponent, StatusPageSettings } from "@/lib/status-page";
import { useConfirm } from "@/components/ui/useConfirm";
import { SaveBar } from "@/components/ui/SaveBar";

interface ItemChoice {
  id: string;
  number: string;
  name: string;
}

const blank = (v: { en: string | null; ar: string | null } | null | undefined) => ({ en: v?.en ?? "", ar: v?.ar ?? "" });
const input = (v: { en: string; ar: string }) => ({ en: v.en.trim() || null, ar: v.ar.trim() || null });

/** A component's public name, description, group and place. */
function ComponentForm({ component, csrfToken, onSaved, onRemoved }: {
  component: StatusComponent;
  csrfToken: string;
  onSaved: (c: StatusComponent) => void;
  onRemoved: () => void;
}) {
  const confirm = useConfirm();
  const t = useTranslations("statusPage.settings");
  const id = useId();
  const { status, run } = useSaver();
  const [name, setName] = useState(blank(component.name));
  const [description, setDescription] = useState(blank(component.description));
  const [group, setGroup] = useState(blank(component.group));
  const [order, setOrder] = useState(component.sortOrder);
  const [active, setActive] = useState(component.active);
  return (
    <form className="space-y-3" onSubmit={async (e) => {
      e.preventDefault();
      const saved = await run(() => putJson<StatusComponent>(`/v1/status-page/components/${component.id}`, {
        name: input(name), description: input(description), group: input(group), clearGroup: !group.en.trim() && !group.ar.trim(), sortOrder: order, active,
      }, csrfToken, { "If-Match": component.etag }));
      if (saved) onSaved(saved);
    }}>
      <BilingualInputs id={`${id}-name`} label={t("name")} en={name.en} ar={name.ar} onChange={setName} maxLength={120} />
      <BilingualInputs id={`${id}-description`} label={t("description")} en={description.en} ar={description.ar} onChange={setDescription} maxLength={500} />
      <BilingualInputs id={`${id}-group`} label={t("group")} en={group.en} ar={group.ar} onChange={setGroup} maxLength={120} />
      <div className="flex flex-wrap items-end gap-4">
        <label className="space-y-1 text-sm"><span className="block font-semibold">{t("order")}</span>
          <input type="number" className={`${inputClass} w-24`} value={order} onChange={(e) => setOrder(Number(e.target.value) || 0)} /></label>
        <label className="flex items-center gap-2"><input type="checkbox" checked={active} onChange={(e) => setActive(e.target.checked)} />{t("shown")}</label>
      </div>
      <div className="flex flex-wrap gap-2">
        <button type="submit" className={smallButton}>{t("save")}</button>
        <button type="button" className={`${dangerButton} px-2 py-1 text-sm`} onClick={async () => { if (await confirm({ title: t("remove") })) (async () => {
          const removed = await run(async () => {
            await deleteRequest(`/v1/status-page/components/${component.id}`, csrfToken);
            return true;
          });
          if (removed) onRemoved();
        })(); }}>{t("remove")}</button>
      </div>
      <SaveStatusLine status={status} />
    </form>
  );
}

/**
 * Settings → Status page (module 26, task N3; `statuspage.manage`): on or off, automatic
 * publishing of Zelvo's suggestions (off by default, decision 7), the page's own host among the
 * verified custom domains (decision 6), and the components: business services and applications of
 * the CMDB with public names in English and Arabic.
 */
export function StatusPageSettingsForm({ settings: initial, components: initialComponents, items, csrfToken }: {
  settings: StatusPageSettings;
  components: StatusComponent[];
  items: ItemChoice[];
  csrfToken: string;
}) {
  const t = useTranslations("statusPage.settings");
  const locale = useLocale() as Locale;
  const id = useId();
  const { status, run } = useSaver();
  const adding = useSaver();
  const [settings, setSettings] = useState(initial);
  const [components, setComponents] = useState(initialComponents);
  const [itemId, setItemId] = useState("");
  const [editing, setEditing] = useState<string | null>(null);
  const free = items.filter((i) => !components.some((c) => c.configurationItemId === i.id));

  return (
    <div className="space-y-8">
      <form className="space-y-3" data-testid="status-page-settings" onSubmit={async (e) => {
        e.preventDefault();
        const saved = await run(() => putJson<StatusPageSettings>("/v1/settings/status-page",
          { enabled: settings.enabled, automaticPublishing: settings.automaticPublishing, host: settings.host }, csrfToken, { "If-Match": settings.etag }));
        if (saved) setSettings(saved);
      }}>
        <label className="flex items-center gap-2"><input type="checkbox" checked={settings.enabled} onChange={(e) => setSettings({ ...settings, enabled: e.target.checked })} />{t("enabled")}</label>
        <div>
          <label className="flex items-center gap-2"><input type="checkbox" checked={settings.automaticPublishing} aria-describedby={`${id}-auto`}
            onChange={(e) => setSettings({ ...settings, automaticPublishing: e.target.checked })} />{t("automatic")}</label>
          <p id={`${id}-auto`} className="ms-6 text-sm text-ink-muted">{t("automaticHint")}</p>
        </div>
        <label className="block space-y-1"><span className="block font-semibold">{t("host")}</span>
          <select className={inputClass} value={settings.host ?? ""} aria-describedby={`${id}-host`} onChange={(e) => setSettings({ ...settings, host: e.target.value || null })}>
            <option value="">{t("noHost")}</option>
            {settings.hosts.map((h) => <option key={h} value={h}>{h}</option>)}
          </select></label>
        <p id={`${id}-host`} className="text-sm text-ink-muted">{t("hostHint")}</p>
        <SaveBar saveLabel={t("save")} statusSlot={<SaveStatusLine status={status} />} />
      </form>

      <section aria-labelledby={`${id}-components`} className="space-y-3">
        <h2 id={`${id}-components`} className="text-xl font-bold">{t("componentsHeading")}</h2>
        <p>{t("componentsIntro")}</p>
        <ul className="space-y-3">
          {components.map((c) => (
            <li key={c.id} className="space-y-2 rounded-card border border-line p-(--space-card) bg-surface shadow-card" data-testid="status-settings-component">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <p className="font-semibold"><bdi dir="auto">{textOf(c.name, locale)}</bdi> <span className="text-sm text-ink-muted"><bdi dir="ltr" className="whitespace-nowrap">{c.itemNumber}</bdi> {c.itemName}</span>
                  {!c.active && <span className="ms-2 text-sm text-ink-muted">{t("hidden")}</span>}</p>
                <button type="button" className={smallButton} aria-expanded={editing === c.id} onClick={() => setEditing(editing === c.id ? null : c.id)}>{t("edit")}</button>
<ClientChip kind="status-component" id={c.id} />
              </div>
              {editing === c.id && (
                <ComponentForm component={c} csrfToken={csrfToken}
                  onSaved={(saved) => { setComponents(components.map((x) => (x.id === saved.id ? saved : x))); setEditing(null); }}
                  onRemoved={() => { setComponents(components.filter((x) => x.id !== c.id)); setEditing(null); }} />
              )}
            </li>
          ))}
        </ul>
        <form className="flex flex-wrap items-end gap-2" onSubmit={async (e) => {
          e.preventDefault();
          if (!itemId) return;
          const created = await adding.run(() => postJson<StatusComponent>("/v1/status-page/components", { configurationItemId: itemId }, csrfToken));
          if (created) {
            setComponents([...components, created]);
            setItemId("");
            setEditing(created.id);
          }
        }}>
          <label className="space-y-1"><span className="block font-semibold">{t("addLabel")}</span>
            <select className={inputClass} value={itemId} onChange={(e) => setItemId(e.target.value)}>
              <option value="">{t("choose")}</option>
              {free.map((i) => <option key={i.id} value={i.id}>{i.number} {i.name}</option>)}
            </select></label>
          <button type="submit" className={primaryButton} disabled={!itemId}>{t("add")}</button>
        </form>
        <SaveStatusLine status={adding.status} />
      </section>
    </div>
  );
}
