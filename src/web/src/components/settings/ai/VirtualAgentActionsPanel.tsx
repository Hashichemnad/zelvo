"use client";

import { useId, useState, type FormEvent } from "react";
import { useTranslations } from "next-intl";
import { ApiError, getJson, patchJson, postJson } from "@/lib/client-api";
import { textIn } from "@/lib/channels";
import {
  targetOf,
  type VirtualAgentAction,
  type VirtualAgentActionChoices,
  type VirtualAgentActionKind,
  type VirtualAgentApproval,
} from "@/lib/virtual-agent";
import { cellClass, inputClass, primaryButton, secondaryButton, tableClass } from "../integrations/ui";

const kinds: VirtualAgentActionKind[] = ["ZelvoTool", "McpTool", "Connector", "Script"];
const approvals: VirtualAgentApproval[] = ["None", "PersonConfirms", "StaffApproves"];

interface InputRow {
  key: string;
  en: string;
  ar: string;
  required: boolean;
}

/**
 * Settings → AI → Virtual agent actions (module 23, task V2; decision 15): what the virtual agent
 * may do for people, listed by administrators. Each action names what carries it out (a Zelvo
 * tool as an AI agent, a customer's MCP tool, a REST connector operation or a script), what it
 * asks for, who may ask, whether WhatsApp, SMS and Teams users must prove who they are with a code
 * to their email, and who approves it.
 */
export function VirtualAgentActionsPanel({
  initial,
  choices,
  csrfToken,
  locale,
}: {
  initial: VirtualAgentAction[];
  choices: VirtualAgentActionChoices;
  csrfToken: string;
  locale: string;
}) {
  const t = useTranslations("settings.ai.virtualAgentActions");
  const tAi = useTranslations("settings.ai");
  const [actions, setActions] = useState(initial);
  const [editing, setEditing] = useState<VirtualAgentAction | "new" | null>(null);

  async function reload() {
    setActions(await getJson<VirtualAgentAction[]>("/v1/ai/virtual-agent/actions"));
  }

  async function toggle(action: VirtualAgentAction) {
    await patchJson(`/v1/ai/virtual-agent/actions/${action.id}`, { active: !action.active }, csrfToken);
    await reload();
  }

  return (
    <section className="space-y-4" aria-labelledby="va-actions-title">
      <h2 id="va-actions-title" className="text-xl font-semibold">{t("title")}</h2>
      <p className="text-ink-muted">{t("intro")}</p>
      {actions.length === 0 ? (
        <p>{t("empty")}</p>
      ) : (
        <div className="max-w-full overflow-x-auto">
          <table className={tableClass}>
            <caption className="sr-only">{t("title")}</caption>
            <thead>
              <tr>
                <th scope="col" className={cellClass}>{t("fields.name")}</th>
                <th scope="col" className={cellClass}>{t("fields.kind")}</th>
                <th scope="col" className={cellClass}>{t("fields.approval")}</th>
                <th scope="col" className={cellClass}>{t("fields.sensitive")}</th>
                <th scope="col" className={cellClass}>{t("fields.active")}</th>
                <th scope="col" className={cellClass}><span className="sr-only">{t("actions")}</span></th>
              </tr>
            </thead>
            <tbody>
              {actions.map((action) => (
                <tr key={action.id} data-testid="va-action">
                  <td className={cellClass}>
                    <span className="block font-semibold" dir="auto">{textIn(action.name, locale)}</span>
                    <span className="block text-sm text-ink-muted" dir="ltr">{action.key}</span>
                  </td>
                  <td className={cellClass}>{t(`kinds.${action.kind}`)}</td>
                  <td className={cellClass}>{t(`approvals.${action.approval}`)}</td>
                  <td className={cellClass}>{action.sensitive ? t("yes") : t("no")}</td>
                  <td className={cellClass}>{action.active ? t("on") : t("off")}</td>
                  <td className={cellClass}>
                    <div className="flex flex-wrap gap-2">
                      <button type="button" className={secondaryButton} onClick={() => setEditing(action)} aria-label={t("editNamed", { name: textIn(action.name, locale) })}>
                        {t("edit")}
                      </button>
                      <button type="button" className={secondaryButton} onClick={() => void toggle(action)}>
                        {action.active ? t("switchOff") : t("switchOn")}
                      </button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {editing === null ? (
        <button type="button" className={primaryButton} onClick={() => setEditing("new")}>{t("add")}</button>
      ) : (
        <ActionForm
          key={editing === "new" ? "new" : editing.id}
          action={editing === "new" ? null : editing}
          choices={choices}
          csrfToken={csrfToken}
          locale={locale}
          failedText={tAi("failed")}
          onSaved={async () => {
            setEditing(null);
            await reload();
          }}
          onCancel={() => setEditing(null)}
        />
      )}
    </section>
  );
}

function ActionForm({
  action,
  choices,
  csrfToken,
  locale,
  failedText,
  onSaved,
  onCancel,
}: {
  action: VirtualAgentAction | null;
  choices: VirtualAgentActionChoices;
  csrfToken: string;
  locale: string;
  failedText: string;
  onSaved: () => Promise<void>;
  onCancel: () => void;
}) {
  const t = useTranslations("settings.ai.virtualAgentActions");
  const id = useId();
  const [key, setKey] = useState(action?.key ?? "");
  const [nameEn, setNameEn] = useState(action?.name.en ?? "");
  const [nameAr, setNameAr] = useState(action?.name.ar ?? "");
  const [descriptionEn, setDescriptionEn] = useState(action?.description.en ?? "");
  const [descriptionAr, setDescriptionAr] = useState(action?.description.ar ?? "");
  const [kind, setKind] = useState<VirtualAgentActionKind>(action?.kind ?? "Connector");
  const [tool, setTool] = useState(action?.tool ?? "");
  const [agentClientId, setAgentClientId] = useState(action?.agentClientId ?? "");
  const [mcpServerId, setMcpServerId] = useState(action?.mcpServerId ?? "");
  const [connectorId, setConnectorId] = useState(action?.connectorId ?? "");
  const [operation, setOperation] = useState(action?.operation ?? "");
  const [scriptId, setScriptId] = useState(action?.scriptId ?? "");
  const [inputs, setInputs] = useState<InputRow[]>(
    (action?.inputs ?? []).map((i) => ({ key: i.key, en: i.label.en ?? "", ar: i.label.ar ?? "", required: i.required })),
  );
  const [roleKeys, setRoleKeys] = useState<string[]>(action?.roleKeys ?? []);
  const [customerGroupIds, setCustomerGroupIds] = useState<string[]>(action?.customerGroupIds ?? []);
  const [signedInOnly, setSignedInOnly] = useState(action?.signedInOnly ?? true);
  const [sensitive, setSensitive] = useState(action?.sensitive ?? false);
  const [approval, setApproval] = useState<VirtualAgentApproval>(action?.approval ?? "PersonConfirms");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const toggleIn = (list: string[], value: string) => (list.includes(value) ? list.filter((v) => v !== value) : [...list, value]);
  const agentTools = choices.agents.find((a) => a.clientId === agentClientId)?.tools ?? [];
  const serverTools = choices.servers.find((s) => s.id === mcpServerId)?.tools ?? [];
  const operations = choices.connectors.find((c) => c.id === connectorId)?.operations ?? [];

  async function save(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    const body = {
      ...(action ? {} : { key: key.trim() }),
      name: { en: nameEn.trim() || null, ar: nameAr.trim() || null },
      description: { en: descriptionEn.trim() || null, ar: descriptionAr.trim() || null },
      kind,
      ...targetOf(kind, { tool, agentClientId, mcpServerId, connectorId, operation, scriptId }),
      inputs: inputs.filter((i) => i.key.trim()).map((i) => ({ key: i.key.trim(), label: { en: i.en.trim() || null, ar: i.ar.trim() || null }, required: i.required })),
      roleKeys,
      customerGroupIds,
      signedInOnly: signedInOnly || sensitive,
      sensitive,
      approval,
    };
    try {
      if (action) await patchJson(`/v1/ai/virtual-agent/actions/${action.id}`, body, csrfToken);
      else await postJson("/v1/ai/virtual-agent/actions", body, csrfToken);
      await onSaved();
    } catch (refused) {
      const errors = refused instanceof ApiError ? (refused.details.errors as Record<string, string[]> | undefined) : undefined;
      setError(refused instanceof ApiError && refused.code === "key-taken" ? t("keyTaken") : errors ? Object.values(errors).flat().join(" ") : failedText);
    } finally {
      setBusy(false);
    }
  }

  const select = (labelKey: string, value: string, set: (v: string) => void, options: { value: string; label: string }[]) => (
    <div>
      <label htmlFor={`${id}-${labelKey}`} className="block font-semibold">{t(`fields.${labelKey}`)}</label>
      <select id={`${id}-${labelKey}`} className={inputClass} value={value} onChange={(e) => set(e.target.value)} required>
        <option value="">{t("choose")}</option>
        {options.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
      </select>
    </div>
  );

  return (
    <form onSubmit={save} className="space-y-4 rounded-control border border-line p-4" data-testid="va-action-form" noValidate>
      <h3 className="text-lg font-semibold">{action ? t("editTitle") : t("addTitle")}</h3>
      {!action && (
        <div>
          <label htmlFor={`${id}-key`} className="block font-semibold">{t("fields.key")}</label>
          <input id={`${id}-key`} className={inputClass} dir="ltr" value={key} onChange={(e) => setKey(e.target.value)} required aria-describedby={`${id}-key-hint`} />
          <p id={`${id}-key-hint`} className="text-sm text-ink-muted">{t("hints.key")}</p>
        </div>
      )}
      <div className="grid gap-3 sm:grid-cols-2">
        <div>
          <label htmlFor={`${id}-name-en`} className="block font-semibold">{t("fields.nameEn")}</label>
          <input id={`${id}-name-en`} className={inputClass} dir="ltr" lang="en" value={nameEn} onChange={(e) => setNameEn(e.target.value)} />
        </div>
        <div>
          <label htmlFor={`${id}-name-ar`} className="block font-semibold">{t("fields.nameAr")}</label>
          <input id={`${id}-name-ar`} className={inputClass} dir="rtl" lang="ar" value={nameAr} onChange={(e) => setNameAr(e.target.value)} />
        </div>
        <div>
          <label htmlFor={`${id}-desc-en`} className="block font-semibold">{t("fields.descriptionEn")}</label>
          <textarea id={`${id}-desc-en`} className={inputClass} dir="ltr" lang="en" rows={2} value={descriptionEn} onChange={(e) => setDescriptionEn(e.target.value)} />
        </div>
        <div>
          <label htmlFor={`${id}-desc-ar`} className="block font-semibold">{t("fields.descriptionAr")}</label>
          <textarea id={`${id}-desc-ar`} className={inputClass} dir="rtl" lang="ar" rows={2} value={descriptionAr} onChange={(e) => setDescriptionAr(e.target.value)} />
        </div>
      </div>
      <fieldset>
        <legend className="font-semibold">{t("fields.kind")}</legend>
        {kinds.map((k) => (
          <label key={k} className="me-4 inline-flex items-center gap-2">
            <input type="radio" name={`${id}-kind`} checked={kind === k} onChange={() => setKind(k)} />
            {t(`kinds.${k}`)}
          </label>
        ))}
      </fieldset>
      <div className="grid gap-3 sm:grid-cols-2">
        {kind === "ZelvoTool" && (
          <>
            {select("agent", agentClientId, setAgentClientId, choices.agents.map((a) => ({ value: a.clientId, label: a.name })))}
            {select("tool", tool, setTool, agentTools.map((name) => ({ value: name, label: name })))}
          </>
        )}
        {kind === "McpTool" && (
          <>
            {select("server", mcpServerId, setMcpServerId, choices.servers.map((s) => ({ value: s.id, label: s.name })))}
            {select("tool", tool, setTool, serverTools.map((name) => ({ value: name, label: name })))}
          </>
        )}
        {kind === "Connector" && (
          <>
            {select("connector", connectorId, setConnectorId, choices.connectors.map((c) => ({ value: c.id, label: c.name })))}
            {select("operation", operation, setOperation, operations.map((o) => ({ value: o.key, label: textIn(o.name, locale) || o.key })))}
          </>
        )}
        {kind === "Script" && select("script", scriptId, setScriptId, choices.scripts.map((s) => ({ value: s.id, label: textIn(s.name, locale) || s.key })))}
      </div>
      <p className="text-sm text-ink-muted">{t(`hints.${kind}`)}</p>

      <fieldset className="space-y-2">
        <legend className="font-semibold">{t("fields.inputs")}</legend>
        <p className="text-sm text-ink-muted">{t("hints.inputs")}</p>
        {inputs.map((input, index) => (
          <div key={index} className="grid gap-2 sm:grid-cols-[1fr_2fr_2fr_auto]" data-testid="va-input">
            <input aria-label={t("fields.inputKey")} className={inputClass} dir="ltr" value={input.key}
              onChange={(e) => setInputs(inputs.map((i, n) => (n === index ? { ...i, key: e.target.value } : i)))} />
            <input aria-label={t("fields.inputEn")} className={inputClass} dir="ltr" lang="en" value={input.en}
              onChange={(e) => setInputs(inputs.map((i, n) => (n === index ? { ...i, en: e.target.value } : i)))} />
            <input aria-label={t("fields.inputAr")} className={inputClass} dir="rtl" lang="ar" value={input.ar}
              onChange={(e) => setInputs(inputs.map((i, n) => (n === index ? { ...i, ar: e.target.value } : i)))} />
            <div className="flex items-center gap-2">
              <label className="inline-flex items-center gap-1">
                <input type="checkbox" checked={input.required} onChange={(e) => setInputs(inputs.map((i, n) => (n === index ? { ...i, required: e.target.checked } : i)))} />
                {t("fields.required")}
              </label>
              <button type="button" className={secondaryButton} onClick={() => setInputs(inputs.filter((_, n) => n !== index))}>{t("remove")}</button>
            </div>
          </div>
        ))}
        {inputs.length < 5 && (
          <button type="button" className={secondaryButton} onClick={() => setInputs([...inputs, { key: "", en: "", ar: "", required: true }])}>{t("addInput")}</button>
        )}
      </fieldset>

      <fieldset>
        <legend className="font-semibold">{t("fields.roles")}</legend>
        <p className="text-sm text-ink-muted">{t("hints.audience")}</p>
        {choices.roles.map((role) => (
          <label key={role.key} className="me-4 inline-flex items-center gap-2">
            <input type="checkbox" checked={roleKeys.includes(role.key)} onChange={() => setRoleKeys(toggleIn(roleKeys, role.key))} />
            {textIn(role.name, locale) || role.key}
          </label>
        ))}
      </fieldset>
      {choices.customerGroups.length > 0 && (
        <fieldset>
          <legend className="font-semibold">{t("fields.customerGroups")}</legend>
          {choices.customerGroups.map((group) => (
            <label key={group.id} className="me-4 inline-flex items-center gap-2">
              <input type="checkbox" checked={customerGroupIds.includes(group.id)} onChange={() => setCustomerGroupIds(toggleIn(customerGroupIds, group.id))} />
              {textIn(group.name, locale)}
            </label>
          ))}
        </fieldset>
      )}
      <label className="flex items-center gap-2">
        <input type="checkbox" checked={signedInOnly || sensitive} disabled={sensitive} onChange={(e) => setSignedInOnly(e.target.checked)} />
        {t("fields.signedInOnly")}
      </label>
      <div>
        <label className="flex items-center gap-2">
          <input type="checkbox" checked={sensitive} onChange={(e) => setSensitive(e.target.checked)} aria-describedby={`${id}-sensitive-hint`} />
          {t("fields.sensitive")}
        </label>
        <p id={`${id}-sensitive-hint`} className="text-sm text-ink-muted">{t("hints.sensitive")}</p>
      </div>
      <fieldset>
        <legend className="font-semibold">{t("fields.approval")}</legend>
        {approvals.map((a) => (
          <label key={a} className="block">
            <input type="radio" name={`${id}-approval`} className="me-2" checked={approval === a} onChange={() => setApproval(a)} />
            {t(`approvals.${a}`)}
          </label>
        ))}
      </fieldset>
      {error && <p role="alert" className="text-bad">{error}</p>}
      <div className="flex flex-wrap gap-2">
        <button type="submit" className={primaryButton} disabled={busy}>{t("save")}</button>
        <button type="button" className={secondaryButton} onClick={onCancel}>{t("cancel")}</button>
      </div>
    </form>
  );
}
