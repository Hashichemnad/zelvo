"use client";

import { useId } from "react";
import { useLocale, useTranslations } from "next-intl";
import { ConditionRow } from "@/components/events/EventRulesEditor";
import { secondaryButton, smallButton } from "@/components/directory/common";
import { fieldInput } from "@/components/forms/ui";
import { SectionCard } from "@/components/ui";
import type { Locale } from "@/i18n/routing";
import { emptyCondition, type EventCondition } from "@/lib/events";
import type { Names, RunbookAutomatic, RunbookTrigger } from "@/lib/runbooks";

/** What triggers can name. */
export interface TriggerChoices {
  sources: { id: string; name: string }[];
  classes: { id: string; path: { en: string | null; ar: string | null } }[];
  services: { id: string; number: string; name: string }[];
  categories: { id: string; name: Names }[];
}

const limits = [
  { key: "perItemPerHour", min: 1, max: 60 },
  { key: "atATime", min: 1, max: 20 },
  { key: "pauseAfterFailures", min: 1, max: 20 },
  { key: "verifyMinutes", min: 0, max: 240 },
] as const;

/** When the runbook may start by itself, and its limits (task R2): part of the version that is approved. */
export function AutomaticEditor({ value, choices, onChange }: { value: RunbookAutomatic; choices: TriggerChoices; onChange: (value: RunbookAutomatic) => void }) {
  const t = useTranslations("runbooks.automatic");
  const id = useId();
  const set = (change: Partial<RunbookAutomatic>) => onChange({ ...value, ...change });
  const setTrigger = (index: number, trigger: RunbookTrigger) => set({ triggers: value.triggers.map((x, i) => (i === index ? trigger : x)) });
  return (
    <SectionCard title={t("title")} id={`${id}-automatic`}>
      <div className="space-y-4" data-testid="runbook-automatic">
        <p className="text-sm text-ink-muted">{t("intro")}</p>
        {value.triggers.length === 0 && <p>{t("noTriggers")}</p>}
        {value.triggers.map((trigger, index) => (
          <fieldset key={index} className="space-y-3 rounded-card border border-line p-3" data-testid="runbook-trigger">
            <legend className="px-1 font-semibold">{t(trigger.kind === "Alert" ? "alertTrigger" : "incidentTrigger", { number: index + 1 })}</legend>
            {trigger.kind === "Alert"
              ? <AlertTrigger trigger={trigger} choices={choices} onChange={(next) => setTrigger(index, next)} />
              : <IncidentTrigger trigger={trigger} choices={choices} onChange={(next) => setTrigger(index, next)} />}
            <button type="button" className={smallButton} onClick={() => set({ triggers: value.triggers.filter((_, i) => i !== index) })}>{t("removeTrigger", { number: index + 1 })}</button>
          </fieldset>
        ))}
        {value.triggers.length < 10 && (
          <div className="flex flex-wrap gap-2">
            <button type="button" className={secondaryButton} onClick={() => set({ triggers: [...value.triggers, { kind: "Alert", match: "All", conditions: [emptyCondition("severity")] }] })}>{t("addAlert")}</button>
            <button type="button" className={secondaryButton} onClick={() => set({ triggers: [...value.triggers, { kind: "Incident", match: "All", conditions: [] }] })}>{t("addIncident")}</button>
          </div>
        )}
        <label className="flex items-start gap-2">
          <input type="checkbox" className="mt-0.5 size-5" checked={value.startItself} onChange={(e) => set({ startItself: e.target.checked })} />
          <span><span className="font-semibold">{t("startItself")}</span><span className="block text-sm text-ink-muted">{t("startItselfHint")}</span></span>
        </label>
        <label className="flex items-start gap-2">
          <input type="checkbox" className="mt-0.5 size-5" checked={value.inMaintenance} onChange={(e) => set({ inMaintenance: e.target.checked })} />
          <span className="font-semibold">{t("inMaintenance")}</span>
        </label>
        <div className="grid gap-3 sm:grid-cols-2">
          {limits.map((limit) => (
            <label key={limit.key} className="block space-y-1">
              <span className="block text-sm font-semibold">{t(limit.key)}</span>
              <input type="number" className={fieldInput} min={limit.min} max={limit.max} value={Number.isNaN(value[limit.key]) ? "" : value[limit.key]} onChange={(e) => set({ [limit.key]: e.target.valueAsNumber })} />
              <span className="block text-sm text-ink-muted">{t(`${limit.key}Hint`)}</span>
            </label>
          ))}
        </div>
      </div>
    </SectionCard>
  );
}

interface TriggerProps {
  trigger: RunbookTrigger;
  choices: TriggerChoices;
  onChange: (trigger: RunbookTrigger) => void;
}

function AlertTrigger({ trigger, choices, onChange }: TriggerProps) {
  const t = useTranslations("events.rules");
  const conditions = trigger.conditions;
  return (
    <>
      <label className="block max-w-xs space-y-1">
        <span className="block text-sm">{t("match")}</span>
        <select className={fieldInput} value={trigger.match} onChange={(e) => onChange({ ...trigger, match: e.target.value as "All" | "Any" })}>
          <option value="All">{t("matchAll")}</option>
          <option value="Any">{t("matchAny")}</option>
        </select>
      </label>
      {conditions.map((condition, i) => (
        <ConditionRow key={i} index={i} condition={condition} choices={choices} onChange={(c) => onChange({ ...trigger, conditions: conditions.map((x, n) => (n === i ? c : x)) })}
          onRemove={() => onChange({ ...trigger, conditions: conditions.filter((_, n) => n !== i) })} />
      ))}
      {conditions.length < 20 && <button type="button" className={secondaryButton} onClick={() => onChange({ ...trigger, conditions: [...conditions, emptyCondition("severity")] })}>{t("addCondition")}</button>}
    </>
  );
}

/** Incidents: categories, configuration item classes and the lowest priority; all that are filled in must hold. */
function IncidentTrigger({ trigger, choices, onChange }: TriggerProps) {
  const t = useTranslations("runbooks.automatic");
  const locale = useLocale() as Locale;
  const of = (field: string) => trigger.conditions.find((c) => c.field === field);
  const ids = (field: string) => (Array.isArray(of(field)?.value) ? (of(field)!.value as string[]) : []);
  const change = (field: string, condition: EventCondition | null) => onChange({ ...trigger, conditions: [...trigger.conditions.filter((c) => c.field !== field), ...(condition ? [condition] : [])] });
  const label = (n: Names) => n[locale] ?? n.en ?? n.ar ?? "";
  const select = (field: string, text: string, options: { id: string; name: string }[]) => (
    <label className="block space-y-1">
      <span className="block text-sm font-semibold">{text}</span>
      <select multiple className={`${fieldInput} min-h-32`} value={ids(field)} onChange={(e) => {
        const chosen = [...e.target.selectedOptions].map((o) => o.value);
        change(field, chosen.length ? { field, op: of(field)?.op ?? "in", value: chosen } : null);
      }}>
        {options.map((o) => <option key={o.id} value={o.id}>{o.name}</option>)}
      </select>
    </label>
  );
  return (
    <div className="grid gap-3 sm:grid-cols-2">
      {select("category", t("categories"), choices.categories.map((c) => ({ id: c.id, name: label(c.name) })))}
      {select("ciClass", t("classes"), choices.classes.map((c) => ({ id: c.id, name: label(c.path) })))}
      <label className="block space-y-1">
        <span className="block text-sm font-semibold">{t("priority")}</span>
        <select className={fieldInput} value={typeof of("priority")?.value === "number" ? String(of("priority")!.value) : ""} onChange={(e) => change("priority", e.target.value ? { field: "priority", op: "lte", value: Number(e.target.value) } : null)}>
          <option value="">{t("anyPriority")}</option>
          {[1, 2, 3, 4, 5].map((p) => <option key={p} value={p}>{t("priorityUpTo", { priority: p })}</option>)}
        </select>
      </label>
    </div>
  );
}
