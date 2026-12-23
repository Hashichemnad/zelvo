"use client";

import { useId, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { BilingualInputs, dangerButton, primaryButton, SaveStatusLine, secondaryButton, smallButton, useSaver } from "@/components/directory/common";
import { fieldInput } from "@/components/forms/ui";
import { deleteRequest, postJson, putJson } from "@/lib/client-api";
import { selectableNodes, textOf, type GroupSummary, type TreeNode } from "@/lib/directory";
import {
  alertSeverities, conditionFields, emptyCondition, eventRuleActions, fieldOf, operatorsOf,
  type ConditionField, type EventCondition, type EventRule, type EventSettings,
} from "@/lib/events";
import type { Locale } from "@/i18n/routing";
import { useConfirm } from "@/components/ui/useConfirm";

export interface EventRuleChoices {
  sources: { id: string; name: string }[];
  classes: { id: string; path: { en: string | null; ar: string | null } }[];
  services: { id: string; number: string; name: string }[];
  groups: GroupSummary[];
  categories: TreeNode[];
  locations: TreeNode[];
  /** Task R2: the runbooks a rule can run. */
  runbooks?: { id: string; number: string; name: { en?: string | null; ar?: string | null }; active: boolean; approvedVersion: number | null }[];
}

type Draft = Omit<EventRule, "id" | "position" | "updatedAt" | "etag">;

const blank: Draft = {
  name: { en: "", ar: "" }, active: true, match: "All", conditions: [], action: "CreateIncident", groupId: null, categoryId: null, locationId: null,
  priority: null, recipients: [], closeOnClear: false, runbookId: null,
};

const days = [1, 2, 3, 4, 5, 6, 7] as const;

/**
 * Settings → Event rules (module 22, task N1; events.manage): ordered rules, the first active one
 * whose conditions match decides once per new alert group: raise an incident, add to the group's
 * incident, notify or ignore; closing the incident when the group clears is the rule's switch.
 */
export function EventRulesEditor({ initial, choices, csrfToken }: { initial: EventRule[]; choices: EventRuleChoices; csrfToken: string }) {
  const confirm = useConfirm();
  const t = useTranslations("events.rules");
  const tActions = useTranslations("events.actions");
  const locale = useLocale() as Locale;
  const { status, run } = useSaver();
  const [rules, setRules] = useState(initial);
  const [editing, setEditing] = useState<string | "new" | null>(null);

  async function move(index: number, by: -1 | 1) {
    const ids = rules.map((r) => r.id);
    const [moved] = ids.splice(index, 1);
    ids.splice(index + by, 0, moved!);
    const saved = await run(() => postJson<EventRule[]>("/v1/event-rules/order", { ids }, csrfToken));
    if (saved) setRules(saved);
  }

  async function remove(rule: EventRule) {
    if (!(await confirm())) return;
    const removed = await run(async () => {
      await deleteRequest(`/v1/event-rules/${rule.id}`, csrfToken);
      return true;
    });
    if (removed) setRules(rules.filter((r) => r.id !== rule.id));
  }

  return (
    <div className="space-y-4" data-testid="event-rules">
      <p className="max-w-3xl">{t("intro")}</p>
      {rules.length === 0 && <p>{t("empty")}</p>}
      <ol className="space-y-3">
        {rules.map((rule, index) => (
          <li key={rule.id} className="space-y-2 rounded-card border border-line p-(--space-card) bg-surface shadow-card" data-testid="event-rule">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <h3 className="text-lg font-semibold">{index + 1}. {textOf(rule.name, locale)}</h3>
              <span className="text-sm">{rule.active ? t("active") : t("inactive")}</span>
            </div>
            <p className="text-sm">{tActions(rule.action)}{rule.closeOnClear ? ` · ${t("closesOnClear")}` : ""} · {t("conditionCount", { count: rule.conditions.length })}</p>
            <div className="flex flex-wrap gap-2">
              <button type="button" className={smallButton} onClick={() => setEditing(editing === rule.id ? null : rule.id)} aria-expanded={editing === rule.id}>{t("edit")}</button>
              <button type="button" className={smallButton} disabled={index === 0} onClick={() => void move(index, -1)}>{t("moveUp", { name: textOf(rule.name, locale) })}</button>
              <button type="button" className={smallButton} disabled={index === rules.length - 1} onClick={() => void move(index, 1)}>{t("moveDown", { name: textOf(rule.name, locale) })}</button>
              <button type="button" className={`${dangerButton} px-2 py-1 text-sm`} onClick={() => void remove(rule)}>{t("remove")}</button>
            </div>
            {editing === rule.id && (
              <RuleForm initial={rule} choices={choices} onCancel={() => setEditing(null)}
                save={async (draft) => {
                  const saved = await run(() => putJson<EventRule>(`/v1/event-rules/${rule.id}`, draft, csrfToken, { "If-Match": rule.etag }));
                  if (saved) {
                    setRules(rules.map((r) => (r.id === saved.id ? saved : r)));
                    setEditing(null);
                  }
                }} />
            )}
          </li>
        ))}
      </ol>
      <SaveStatusLine status={status} />
      {editing === "new" ? (
        <RuleForm initial={blank} choices={choices} onCancel={() => setEditing(null)}
          save={async (draft) => {
            const saved = await run(() => postJson<EventRule>("/v1/event-rules", draft, csrfToken));
            if (saved) {
              setRules([...rules, saved]);
              setEditing(null);
            }
          }} />
      ) : (
        <button type="button" className={primaryButton} onClick={() => setEditing("new")}>{t("add")}</button>
      )}
    </div>
  );
}

function RuleForm({ initial, choices, save, onCancel }: { initial: Draft; choices: EventRuleChoices; save: (draft: Draft) => Promise<void>; onCancel: () => void }) {
  const t = useTranslations("events.rules");
  const tActions = useTranslations("events.actions");
  const locale = useLocale() as Locale;
  const id = useId();
  const [draft, setDraft] = useState<Draft>({ ...initial, name: { en: initial.name.en ?? "", ar: initial.name.ar ?? "" } });
  const set = (change: Partial<Draft>) => setDraft({ ...draft, ...change });
  const setCondition = (index: number, condition: EventCondition) => set({ conditions: draft.conditions.map((c, i) => (i === index ? condition : c)) });
  const otherGroups = draft.recipients.filter((r) => r.startsWith("group:")).map((r) => r.slice(6));
  const toggleRecipient = (recipient: string, on: boolean) =>
    set({ recipients: on ? [...draft.recipients.filter((r) => r !== recipient), recipient] : draft.recipients.filter((r) => r !== recipient) });

  return (
    <form className="space-y-4 rounded-card border border-line p-(--space-card) bg-surface shadow-card" aria-labelledby={`${id}-heading`} noValidate onSubmit={(e) => {
      e.preventDefault();
      void save({ ...draft, name: { en: draft.name.en || null, ar: draft.name.ar || null } });
    }}>
      <h3 id={`${id}-heading`} className="text-lg font-semibold">{initial === blank ? t("add") : t("edit")}</h3>
      <BilingualInputs id={`${id}-name`} label={t("name")} en={draft.name.en ?? ""} ar={draft.name.ar ?? ""} maxLength={150}
        onChange={(name) => set({ name })} />
      <label className="flex items-center gap-2"><input type="checkbox" checked={draft.active} onChange={(e) => set({ active: e.target.checked })} />{t("active")}</label>

      <fieldset className="space-y-2">
        <legend className="font-semibold">{t("conditions")}</legend>
        <label className="block max-w-xs space-y-1">
          <span className="block text-sm">{t("match")}</span>
          <select className={fieldInput} value={draft.match} onChange={(e) => set({ match: e.target.value as "All" | "Any" })}>
            <option value="All">{t("matchAll")}</option>
            <option value="Any">{t("matchAny")}</option>
          </select>
        </label>
        {draft.conditions.length === 0 && <p className="text-sm text-ink-muted">{t("everyAlert")}</p>}
        {draft.conditions.map((condition, index) => (
          <ConditionRow key={index} index={index} condition={condition} choices={choices} onChange={(c) => setCondition(index, c)}
            onRemove={() => set({ conditions: draft.conditions.filter((_, i) => i !== index) })} />
        ))}
        {draft.conditions.length < 20 && (
          <button type="button" className={secondaryButton} onClick={() => set({ conditions: [...draft.conditions, emptyCondition("severity")] })}>{t("addCondition")}</button>
        )}
      </fieldset>

      <fieldset className="space-y-2">
        <legend className="font-semibold">{t("then")}</legend>
        {eventRuleActions.filter((action) => action !== "RunRunbook" || draft.action === action || (choices.runbooks ?? []).length > 0).map((action) => (
          <label key={action} className="flex items-center gap-2">
            <input type="radio" name={`${id}-action`} checked={draft.action === action} onChange={() => set({ action })} />{tActions(action)}
          </label>
        ))}
      </fieldset>

      {draft.action === "RunRunbook" && (
        <div className="space-y-1">
          <label className="block max-w-xl space-y-1">
            <span className="block font-semibold">{t("runbook")}</span>
            <select className={fieldInput} required value={draft.runbookId ?? ""} onChange={(e) => set({ runbookId: e.target.value || null })}>
              <option value="">{t("chooseRunbook")}</option>
              {(choices.runbooks ?? []).filter((r) => (r.active && r.approvedVersion) || r.id === draft.runbookId).map((r) => (
                <option key={r.id} value={r.id}>{r.number} · {textOf({ en: r.name.en ?? null, ar: r.name.ar ?? null }, locale)}</option>
              ))}
            </select>
          </label>
          <p className="max-w-2xl text-sm text-ink-muted">{t("runbookHint")}</p>
        </div>
      )}

      {(draft.action === "CreateIncident" || draft.action === "Notify" || draft.action === "RunRunbook") && (
        <div className="grid gap-3 sm:grid-cols-2">
          <label className="block space-y-1">
            <span className="block font-semibold">{t("group")}</span>
            <select className={fieldInput} value={draft.groupId ?? ""} onChange={(e) => set({ groupId: e.target.value || null })}>
              <option value="">{t("byAssignmentRules")}</option>
              {choices.groups.filter((g) => g.active).map((g) => <option key={g.id} value={g.id}>{textOf(g.name, locale)}</option>)}
            </select>
          </label>
          {(draft.action === "CreateIncident" || draft.action === "RunRunbook") && (
            <>
              <label className="block space-y-1">
                <span className="block font-semibold">{t("category")}</span>
                <select className={fieldInput} value={draft.categoryId ?? ""} onChange={(e) => set({ categoryId: e.target.value || null })}>
                  <option value="">{t("none")}</option>
                  {selectableNodes(choices.categories).map((c) => <option key={c.id} value={c.id}>{textOf(c.path, locale)}</option>)}
                </select>
              </label>
              <label className="block space-y-1">
                <span className="block font-semibold">{t("location")}</span>
                <select className={fieldInput} value={draft.locationId ?? ""} onChange={(e) => set({ locationId: e.target.value || null })}>
                  <option value="">{t("none")}</option>
                  {selectableNodes(choices.locations).map((c) => <option key={c.id} value={c.id}>{textOf(c.path, locale)}</option>)}
                </select>
              </label>
              <label className="block space-y-1">
                <span className="block font-semibold">{t("priority")}</span>
                <select className={fieldInput} value={draft.priority ?? ""} onChange={(e) => set({ priority: e.target.value ? Number(e.target.value) : null })}>
                  <option value="">{t("fromSeverity")}</option>
                  {[1, 2, 3, 4, 5].map((p) => <option key={p} value={p}>{t("priorityValue", { priority: p })}</option>)}
                </select>
              </label>
            </>
          )}
        </div>
      )}

      {draft.action !== "Ignore" && (
        <fieldset className="space-y-1">
          <legend className="font-semibold">{t("notify")}</legend>
          <p className="text-sm text-ink-muted">{t("notifyHint")}</p>
          <label className="flex items-center gap-2"><input type="checkbox" disabled={!draft.groupId} checked={draft.recipients.includes("group")}
            onChange={(e) => toggleRecipient("group", e.target.checked)} />{t("ruleGroup")}</label>
          <label className="flex items-center gap-2"><input type="checkbox" disabled={!draft.groupId} checked={draft.recipients.includes("groupLeads")}
            onChange={(e) => toggleRecipient("groupLeads", e.target.checked)} />{t("ruleGroupLeads")}</label>
          <label className="block max-w-md space-y-1">
            <span className="block text-sm">{t("otherGroups")}</span>
            <select multiple className={`${fieldInput} min-h-24`} value={otherGroups}
              onChange={(e) => set({ recipients: [...draft.recipients.filter((r) => !r.startsWith("group:")), ...Array.from(e.target.selectedOptions, (o) => `group:${o.value}`)] })}>
              {choices.groups.filter((g) => g.active).map((g) => <option key={g.id} value={g.id}>{textOf(g.name, locale)}</option>)}
            </select>
          </label>
        </fieldset>
      )}

      {(draft.action === "CreateIncident" || draft.action === "AddToIncident" || draft.action === "RunRunbook") && (
        <label className="flex items-center gap-2"><input type="checkbox" checked={draft.closeOnClear} onChange={(e) => set({ closeOnClear: e.target.checked })} />{t("closeOnClear")}</label>
      )}
      <div className="flex flex-wrap gap-2">
        <button type="submit" className={primaryButton}>{t("save")}</button>
        <button type="button" className={secondaryButton} onClick={onCancel}>{t("cancel")}</button>
      </div>
    </form>
  );
}

/** One condition on alerts; also used by the triggers of runbooks (task R2). */
export function ConditionRow({ index, condition, choices, onChange, onRemove }: {
  index: number;
  condition: EventCondition;
  choices: Pick<EventRuleChoices, "sources" | "classes" | "services">;
  onChange: (condition: EventCondition) => void;
  onRemove: () => void;
}) {
  const t = useTranslations("events.rules");
  const tFields = useTranslations("events.fields");
  const tOps = useTranslations("events.operators");
  const tSeverities = useTranslations("events.severities");
  const locale = useLocale() as Locale;
  const { field, label } = fieldOf(condition);
  const list = Array.isArray(condition.value) ? (condition.value as string[]) : [];
  const text = typeof condition.value === "string" ? condition.value : "";
  const window = (condition.value ?? {}) as { from?: string; to?: string; days?: number[] };
  const options: { id: string; name: string }[] =
    field === "source" ? choices.sources
      : field === "ciClass" ? choices.classes.map((c) => ({ id: c.id, name: textOf(c.path, locale) }))
        : field === "businessService" ? choices.services.map((s) => ({ id: s.id, name: `${s.number} ${s.name}` }))
          : field === "severity" ? alertSeverities.map((s) => ({ id: s, name: tSeverities(s) })) : [];
  const listOp = condition.op === "in" || condition.op === "notIn";

  return (
    <fieldset className="grid gap-2 rounded-card border border-line p-(--space-card) sm:grid-cols-3 bg-surface shadow-card" data-testid="event-condition">
      <legend className="text-sm font-semibold">{t("conditionNumber", { number: index + 1 })}</legend>
      <label className="block space-y-1">
        <span className="block text-sm">{t("field")}</span>
        <select className={fieldInput} value={field} onChange={(e) => onChange(emptyCondition(e.target.value as ConditionField))}>
          {conditionFields.map((f) => <option key={f} value={f}>{tFields(f)}</option>)}
        </select>
      </label>
      {field === "label" && (
        <label className="block space-y-1">
          <span className="block text-sm">{t("labelName")}</span>
          <input dir="ltr" className={fieldInput} value={label} maxLength={100} onChange={(e) => onChange({ ...condition, field: `label.${e.target.value}` })} />
        </label>
      )}
      <label className="block space-y-1">
        <span className="block text-sm">{t("operator")}</span>
        <select className={fieldInput} value={condition.op} onChange={(e) => {
          const op = e.target.value;
          const toList = (op === "in" || op === "notIn") && !Array.isArray(condition.value);
          const toOne = !(op === "in" || op === "notIn") && Array.isArray(condition.value);
          onChange({ ...condition, op, value: toList ? [] : toOne ? (field === "severity" ? "High" : "") : condition.value });
        }}>
          {operatorsOf(field).map((op) => <option key={op} value={op}>{tOps(op)}</option>)}
        </select>
      </label>
      <div className="sm:col-span-3">
        {field === "timeOfDay" ? (
          <div className="flex flex-wrap items-end gap-3">
            <label className="block space-y-1"><span className="block text-sm">{t("from")}</span>
              <input type="time" dir="ltr" className={fieldInput} value={window.from ?? ""} onChange={(e) => onChange({ ...condition, value: { ...window, from: e.target.value } })} /></label>
            <label className="block space-y-1"><span className="block text-sm">{t("to")}</span>
              <input type="time" dir="ltr" className={fieldInput} value={window.to ?? ""} onChange={(e) => onChange({ ...condition, value: { ...window, to: e.target.value } })} /></label>
            <fieldset className="flex flex-wrap gap-2">
              <legend className="text-sm">{t("days")}</legend>
              {days.map((d) => (
                <label key={d} className="flex items-center gap-1">
                  <input type="checkbox" checked={(window.days ?? []).includes(d)}
                    onChange={(e) => onChange({ ...condition, value: { ...window, days: e.target.checked ? [...(window.days ?? []), d] : (window.days ?? []).filter((x) => x !== d) } })} />
                  {t(`day${d}`)}
                </label>
              ))}
            </fieldset>
          </div>
        ) : options.length > 0 || field === "source" || field === "ciClass" || field === "businessService" ? (
          listOp ? (
            <fieldset className="flex flex-wrap gap-3">
              <legend className="text-sm">{t("values")}</legend>
              {options.length === 0 && <p className="text-sm text-ink-muted">{t("noChoices")}</p>}
              {options.map((o) => (
                <label key={o.id} className="flex items-center gap-1">
                  <input type="checkbox" checked={list.includes(o.id)}
                    onChange={(e) => onChange({ ...condition, value: e.target.checked ? [...list, o.id] : list.filter((x) => x !== o.id) })} />
                  <bdi>{o.name}</bdi>
                </label>
              ))}
            </fieldset>
          ) : (
            <label className="block max-w-xs space-y-1">
              <span className="block text-sm">{t("value")}</span>
              <select className={fieldInput} value={text} onChange={(e) => onChange({ ...condition, value: e.target.value })}>
                {options.map((o) => <option key={o.id} value={o.id}>{o.name}</option>)}
              </select>
            </label>
          )
        ) : condition.op === "empty" || condition.op === "notEmpty" ? null : (
          <label className="block max-w-md space-y-1">
            <span className="block text-sm">{t("value")}</span>
            <input className={fieldInput} dir="auto" value={text} maxLength={300} onChange={(e) => onChange({ ...condition, value: e.target.value })} />
          </label>
        )}
      </div>
      <div className="sm:col-span-3">
        <button type="button" className={smallButton} onClick={onRemove}>{t("removeCondition", { number: index + 1 })}</button>
      </div>
    </fieldset>
  );
}

/** The grouping window and flapping period (Settings → Event rules). */
export function EventSettingsForm({ initial, csrfToken }: { initial: EventSettings; csrfToken: string }) {
  const t = useTranslations("events.settings");
  const id = useId();
  const { status, run, busy } = useSaver();
  const [value, setValue] = useState(initial);
  const valid = Number.isInteger(value.groupingWindowMinutes) && value.groupingWindowMinutes >= 1 && value.groupingWindowMinutes <= 240
    && Number.isInteger(value.flapMinutes) && value.flapMinutes >= 0 && value.flapMinutes <= 240;
  return (
    <form className="max-w-2xl space-y-3 border-t border-line pt-6" aria-labelledby={`${id}-heading`} noValidate onSubmit={(e) => {
      e.preventDefault();
      if (valid) void run(() => putJson<EventSettings>("/v1/settings/events", value, csrfToken)).then((saved) => saved && setValue(saved));
    }}>
      <h2 id={`${id}-heading`} className="text-xl font-semibold">{t("title")}</h2>
      <label className="block space-y-1">
        <span className="block font-semibold">{t("window")}</span>
        <input type="number" dir="ltr" min={1} max={240} className={`${fieldInput} max-w-32`} value={Number.isNaN(value.groupingWindowMinutes) ? "" : value.groupingWindowMinutes}
          onChange={(e) => setValue({ ...value, groupingWindowMinutes: e.target.valueAsNumber })} aria-describedby={`${id}-window`} />
      </label>
      <p id={`${id}-window`} className="text-sm text-ink-muted">{t("windowHint")}</p>
      <label className="block space-y-1">
        <span className="block font-semibold">{t("flap")}</span>
        <input type="number" dir="ltr" min={0} max={240} className={`${fieldInput} max-w-32`} value={Number.isNaN(value.flapMinutes) ? "" : value.flapMinutes}
          onChange={(e) => setValue({ ...value, flapMinutes: e.target.valueAsNumber })} aria-describedby={`${id}-flap`} />
      </label>
      <p id={`${id}-flap`} className="text-sm text-ink-muted">{t("flapHint")}</p>
      {!valid && <p role="alert" className="text-bad">{t("invalid")}</p>}
      <button type="submit" className={primaryButton} disabled={busy || !valid}>{t("save")}</button>
      <SaveStatusLine status={status} />
    </form>
  );
}
