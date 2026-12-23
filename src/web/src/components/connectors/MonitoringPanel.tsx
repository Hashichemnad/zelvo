"use client";

import { ClientChip } from "@/components/clients/ClientChip";
import { useId, useState, type FormEvent } from "react";
import { useLocale, useTranslations } from "next-intl";
import { ApiError, getJson, patchJson, postJson } from "@/lib/client-api";
import { formatDateTime, type DateDisplayOptions } from "@/lib/format";
import type { AlertFormat, EmailAlertRule, MonitoringAlert, MonitoringSource } from "@/lib/connectors";
import type { Mailbox, Page } from "@/lib/channels";
import { selectableNodes, textOf, type GroupSummary, type TreeNode } from "@/lib/directory";
import { Link } from "@/i18n/navigation";
import type { Locale } from "@/i18n/routing";
import { cellClass, codeClass, inputClass, primaryButton, secondaryButton, tableClass } from "../settings/integrations/ui";

type Preset = "alertmanager" | "zabbix" | "datadog" | "email" | "api";

const emptyRule: EmailAlertRule = { sender: "*", subjectPattern: "(?<summary>.+)", bodyPattern: null, clearPattern: null };

/**
 * Settings → Monitoring (module 14, task E7; module 22, task N1): monitoring tools that send
 * alerts by webhook, by email to an Alerts mailbox (parsing rules per sender) or through the events
 * API. What alerts raise is decided by the event rules; adding a source adds a rule that raises
 * incidents for it. The token is shown once, right after it is made.
 */
export function MonitoringPanel({ initial, csrfToken, categories, groups, mailboxes = [], display }: {
  initial: MonitoringSource[]; csrfToken: string; categories: TreeNode[]; groups: GroupSummary[]; mailboxes?: Mailbox[]; display: DateDisplayOptions;
}) {
  const t = useTranslations("connectors.monitoring");
  const locale = useLocale() as Locale;
  const [sources, setSources] = useState(initial);
  const [token, setToken] = useState<{ id: string; token: string } | null>(null);
  const [alerts, setAlerts] = useState<{ id: string; items: MonitoringAlert[] } | null>(null);
  const [name, setName] = useState("");
  const [preset, setPreset] = useState<Preset>("alertmanager");
  const [groupId, setGroupId] = useState("");
  const [categoryId, setCategoryId] = useState("");
  const [mailboxId, setMailboxId] = useState("");
  const [resolveOnClear, setResolveOnClear] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const alertMailboxes = mailboxes.filter((m) => m.purpose === "Alerts");

  async function add(event: FormEvent) {
    event.preventDefault();
    setError(null);
    const format: AlertFormat = preset === "alertmanager" ? "Alertmanager" : preset === "email" ? "Email" : preset === "api" ? "Api" : "Generic";
    try {
      const created = await postJson<{ source: MonitoringSource; token: string }>("/v1/monitoring/sources", {
        name, format, preset: format === "Generic" ? preset : null, groupId: groupId || null, categoryId: categoryId || null, resolveOnClear,
        mailboxId: format === "Email" ? mailboxId || null : null,
        mapping: format === "Email" ? { emailRules: [emptyRule] } : undefined,
      }, csrfToken);
      setSources([...sources, created.source]);
      if (format !== "Email") setToken({ id: created.source.id, token: created.token });
      setName("");
    } catch (e) {
      setError(e instanceof ApiError && e.status === 400 ? t("invalid") : t("error"));
    }
  }

  async function renew(id: string) {
    const renewed = await postJson<{ source: MonitoringSource; token: string }>(`/v1/monitoring/sources/${id}/token`, {}, csrfToken);
    setToken({ id, token: renewed.token });
  }

  async function toggle(source: MonitoringSource) {
    const saved = await patchJson<MonitoringSource>(`/v1/monitoring/sources/${source.id}`, { active: !source.active }, csrfToken);
    setSources(sources.map((s) => (s.id === saved.id ? saved : s)));
  }

  async function showAlerts(id: string) {
    setAlerts({ id, items: (await getJson<Page<MonitoringAlert>>(`/v1/monitoring/sources/${id}/alerts?pageSize=50`)).items });
  }

  return (
    <div className="space-y-6" data-testid="monitoring-panel">
      <p className="max-w-3xl">{t("intro")}</p>
      <p className="max-w-3xl"><Link href="/settings/event-rules" className="text-brand underline">{t("rulesLink")}</Link></p>
      {sources.length === 0 && <p>{t("empty")}</p>}
      {sources.map((s) => (
        <section key={s.id} className="space-y-2 rounded-control border border-line p-4" aria-label={s.name} data-testid="monitoring-source">
          <h3 className="text-lg font-semibold">{s.name}</h3>
<ClientChip kind="monitoring-source" id={s.id} />
          <p className="text-sm text-ink-muted">
            {t(`formats.${s.format}`)} · {s.lastAlertAt ? t("lastAlert", { when: formatDateTime(new Date(s.lastAlertAt), display) }) : t("noAlerts")}
          </p>
          {s.webhookUrl && (
            <>
              <p className="text-sm">{s.format === "Api" ? t("apiHint", { id: s.id }) : t("webhook")}</p>
              {s.format !== "Api" && <code dir="ltr" className={codeClass}>{s.webhookUrl}</code>}
            </>
          )}
          {s.format === "Email" && (
            <EmailRules source={s} csrfToken={csrfToken} mailboxName={mailboxes.find((m) => m.id === s.mailboxId)?.name ?? null}
              onSaved={(saved) => setSources(sources.map((x) => (x.id === saved.id ? saved : x)))} />
          )}
          {token?.id === s.id && (
            <div role="status" className="space-y-1 rounded-control border border-warn p-2">
              <p className="font-semibold">{t("tokenOnce")}</p>
              <code dir="ltr" className={codeClass} data-testid="monitoring-token">{token.token}</code>
            </div>
          )}
          <div className="flex flex-wrap gap-3">
            <label className="flex items-center gap-2"><input type="checkbox" checked={s.active} onChange={() => toggle(s)} />{t("active")}</label>
          </div>
          <div className="flex flex-wrap gap-2">
            {s.format !== "Email" && s.format !== "Api" && <button type="button" className={secondaryButton} onClick={() => renew(s.id)}>{t("renew")}</button>}
            <button type="button" className={secondaryButton} onClick={() => showAlerts(s.id)}>{t("showAlerts")}</button>
          </div>
          {alerts?.id === s.id && (
            <div className="overflow-x-auto rounded-card border border-line bg-surface shadow-card">
              <table className={tableClass}>
                <caption className="px-3 py-2 text-start font-semibold">{t("alerts.title")}</caption>
                <thead>
                  <tr>
                    <th scope="col" className={cellClass}>{t("alerts.summary")}</th>
                    <th scope="col" className={cellClass}>{t("alerts.ticket")}</th>
                    <th scope="col" className={cellClass}>{t("alerts.state")}</th>
                    <th scope="col" className={cellClass}>{t("alerts.count")}</th>
                    <th scope="col" className={cellClass}>{t("alerts.last")}</th>
                  </tr>
                </thead>
                <tbody>
                  {alerts.items.length === 0 && <tr><td colSpan={5} className={cellClass}>{t("noAlerts")}</td></tr>}
                  {alerts.items.map((a) => (
                    <tr key={a.id}>
                      <td className={cellClass}><bdi dir="auto">{a.summary}</bdi></td>
                      <td className={cellClass}>{a.ticketNumber ? <><span dir="ltr">{a.ticketNumber}</span> <span dir="auto">{a.ticketTitle}</span></> : t("alerts.noTicket")}</td>
                      <td className={cellClass}>{t(`alerts.states.${a.state}`)}</td>
                      <td className={cellClass}>{a.count}</td>
                      <td className={cellClass}>{formatDateTime(new Date(a.lastSeenAt), display)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </section>
      ))}

      <form onSubmit={add} className="max-w-2xl space-y-3 rounded-control border border-line p-4" aria-labelledby="add-source-heading" noValidate>
        <h3 id="add-source-heading" className="text-lg font-semibold">{t("add")}</h3>
        <label className="block">
          <span className="block font-semibold">{t("name")}</span>
          <input className={inputClass} value={name} onChange={(e) => setName(e.target.value)} required />
        </label>
        <fieldset className="space-y-1">
          <legend className="font-semibold">{t("tool")}</legend>
          {(["alertmanager", "zabbix", "datadog", "email", "api"] as const).map((p) => (
            <label key={p} className="flex items-center gap-2">
              <input type="radio" name="monitoring-preset" checked={preset === p} onChange={() => setPreset(p)} />
              {t(`presets.${p}`)}
            </label>
          ))}
          <p className="text-sm text-ink-muted">{t(`presetHints.${preset}`)}</p>
        </fieldset>
        {preset === "email" && (
          <label className="block">
            <span className="block font-semibold">{t("mailbox")}</span>
            <select className={inputClass} value={mailboxId} onChange={(e) => setMailboxId(e.target.value)}>
              <option value="">{t("chooseMailbox")}</option>
              {alertMailboxes.map((m) => <option key={m.id} value={m.id}>{m.name}</option>)}
            </select>
            {alertMailboxes.length === 0 && <span className="block text-sm text-ink-muted">{t("noAlertMailboxes")}</span>}
          </label>
        )}
        <p className="text-sm">{t("ruleHint")}</p>
        <div className="grid gap-2 sm:grid-cols-2">
          <label className="block">
            <span className="block font-semibold">{t("group")}</span>
            <select className={inputClass} value={groupId} onChange={(e) => setGroupId(e.target.value)}>
              <option value="">{t("byRules")}</option>
              {groups.filter((g) => g.active).map((g) => <option key={g.id} value={g.id}>{textOf(g.name, locale)}</option>)}
            </select>
          </label>
          <label className="block">
            <span className="block font-semibold">{t("category")}</span>
            <select className={inputClass} value={categoryId} onChange={(e) => setCategoryId(e.target.value)}>
              <option value="">{t("none")}</option>
              {selectableNodes(categories).map((c) => <option key={c.id} value={c.id}>{textOf(c.path, locale)}</option>)}
            </select>
          </label>
        </div>
        <label className="flex items-center gap-2"><input type="checkbox" checked={resolveOnClear} onChange={(e) => setResolveOnClear(e.target.checked)} />{t("resolveOnClear")}</label>
        {error && <p role="alert" className="text-bad">{error}</p>}
        <button type="submit" className={primaryButton}>{t("add")}</button>
      </form>
    </div>
  );
}

/** The parsing rules of an email alert source (task N1): sender, and regular expressions on the subject, body and clearing. */
function EmailRules({ source, csrfToken, mailboxName, onSaved }: { source: MonitoringSource; csrfToken: string; mailboxName: string | null; onSaved: (s: MonitoringSource) => void }) {
  const t = useTranslations("connectors.monitoring.email");
  const id = useId();
  const [rules, setRules] = useState<EmailAlertRule[]>(source.mapping.emailRules?.length ? source.mapping.emailRules : [emptyRule]);
  const [status, setStatus] = useState<"idle" | "saved" | "failed">("idle");
  const set = (index: number, change: Partial<EmailAlertRule>) => setRules(rules.map((r, i) => (i === index ? { ...r, ...change } : r)));

  async function save() {
    try {
      onSaved(await patchJson<MonitoringSource>(`/v1/monitoring/sources/${source.id}`, { mapping: { ...source.mapping, emailRules: rules } }, csrfToken));
      setStatus("saved");
    } catch {
      setStatus("failed");
    }
  }

  return (
    <div className="space-y-2">
      <p className="text-sm">{mailboxName ? t("mailbox", { name: mailboxName }) : t("noMailbox")}</p>
      <p className="text-sm text-ink-muted">{t("hint")}</p>
      {rules.map((rule, index) => (
        <fieldset key={index} className="grid gap-2 rounded-control border border-line p-3 sm:grid-cols-2" data-testid="email-rule">
          <legend className="text-sm font-semibold">{t("rule", { number: index + 1 })}</legend>
          {(["sender", "subjectPattern", "bodyPattern", "clearPattern"] as const).map((field) => (
            <label key={field} className="block space-y-1" htmlFor={`${id}-${index}-${field}`}>
              <span className="block text-sm">{t(field)}</span>
              <input id={`${id}-${index}-${field}`} dir="ltr" className={inputClass} value={rule[field] ?? ""} maxLength={field === "sender" ? 254 : 500}
                onChange={(e) => set(index, { [field]: field === "sender" || field === "subjectPattern" ? e.target.value : e.target.value || null } as Partial<EmailAlertRule>)} />
            </label>
          ))}
          <button type="button" className={secondaryButton} onClick={() => setRules(rules.filter((_, i) => i !== index))} disabled={rules.length === 1}>{t("remove", { number: index + 1 })}</button>
        </fieldset>
      ))}
      <div className="flex flex-wrap gap-2">
        {rules.length < 20 && <button type="button" className={secondaryButton} onClick={() => setRules([...rules, emptyRule])}>{t("add")}</button>}
        <button type="button" className={primaryButton} onClick={() => void save()}>{t("save")}</button>
      </div>
      <p role="status" className={status === "failed" ? "text-bad" : "text-ok"}>{status === "saved" ? t("saved") : status === "failed" ? t("failed") : ""}</p>
    </div>
  );
}
