"use client";

import { useId, useRef, useState, type FormEvent, type ReactNode } from "react";
import { useLocale, useTranslations } from "next-intl";
import { ArrowDown, ArrowUp } from "lucide-react";
import { BilingualInputs, dangerButton, secondaryButton, smallButton } from "@/components/directory/common";
import { fieldInput } from "@/components/forms/ui";
import { SaveBar, SectionCard, useConfirm } from "@/components/ui";
import type { Locale } from "@/i18n/routing";
import { ApiError, deleteRequest, getJson, putJson } from "@/lib/client-api";
import {
  automaticDefault, inputKeysOf, moveStep, newStep, operators, outputKeysOf, placeholdersFor, risks, stepTypes,
  type Condition, type ItemRef, type Names, type Operator, type Risk, type Runbook, type RunbookAutomatic, type RunbookInput, type RunbookParts, type RunbookProblem, type RunbookStep, type RunbookVersion, type StepType,
} from "@/lib/runbooks";
import type { ScriptFieldType } from "@/lib/scripts";
import { AutomaticEditor, type TriggerChoices } from "./AutomaticEditor";
import { useRunbookError } from "./common";

const fieldTypes: ScriptFieldType[] = ["Text", "Number", "Boolean", "Json"];
const list = (text: string) => text.split(/[,،\n]/).map((s) => s.trim()).filter(Boolean);
const pair = (n: Names | null | undefined) => ({ en: n?.en ?? "", ar: n?.ar ?? "" });
const names = (n: { en: string; ar: string }): Names => ({ en: n.en || null, ar: n.ar || null });

interface Choice {
  id: string;
  name: Names;
}

interface Draft {
  classIds: string[];
  groupIds: string[];
  items: ItemRef[];
  inputs: RunbookInput[];
  steps: RunbookStep[];
  changesSystems: boolean;
  changeTemplateId: string;
  proposedRisk: Risk;
  automatic: RunbookAutomatic;
}

function draftOf(v: RunbookVersion | null): Draft {
  return {
    classIds: v?.classes.map((c) => c.id) ?? [], groupIds: v?.groups.map((g) => g.id) ?? [], items: v?.configurationItems ?? [], inputs: v?.inputs ?? [], steps: v?.steps ?? [],
    changesSystems: v?.changesSystems ?? false, changeTemplateId: v?.changeTemplate?.id ?? "", proposedRisk: v?.proposedRisk ?? "Low", automatic: v?.automatic ?? automaticDefault,
  };
}

/** A label above its control. */
function Labelled({ label, hint, children }: { label: string; hint?: string; children: ReactNode }) {
  return (
    <label className="block space-y-1">
      <span className="block text-sm font-semibold">{label}</span>
      {children}
      {hint && <span className="block text-sm text-ink-muted">{hint}</span>}
    </label>
  );
}

/** A condition: which value, how it is compared and with what. */
function ConditionEditor({ legend, value, sources, onChange }: { legend: string; value: Condition; sources: string[]; onChange: (c: Condition) => void }) {
  const t = useTranslations("runbooks.editor");
  const listId = useId();
  return (
    <fieldset className="grid gap-2 sm:grid-cols-3">
      <legend className="text-sm font-semibold">{legend}</legend>
      <Labelled label={t("source")}>
        <input className={fieldInput} dir="ltr" list={listId} value={value.source} maxLength={100} onChange={(e) => onChange({ ...value, source: e.target.value.trim() })} />
        <datalist id={listId}>{sources.map((s) => <option key={s} value={s} />)}</datalist>
      </Labelled>
      <Labelled label={t("operator")}>
        <select className={fieldInput} value={value.operator} onChange={(e) => onChange({ ...value, operator: e.target.value as Operator })}>
          {operators.map((o) => <option key={o} value={o}>{t(`operators.${o}`)}</option>)}
        </select>
      </Labelled>
      {value.operator !== "Empty" && value.operator !== "NotEmpty" && (
        <Labelled label={t("compareWith")}>
          <input className={fieldInput} dir="auto" value={value.value ?? ""} maxLength={500} onChange={(e) => onChange({ ...value, value: e.target.value })} />
        </Labelled>
      )}
    </fieldset>
  );
}

/** What one step does and the texts it is given; also used for its rollback step. */
function StepFields({ step, parts, placeholders, checkSources, onChange, isRollback = false }: {
  step: RunbookStep;
  parts: RunbookParts;
  placeholders: string[];
  checkSources: string[];
  onChange: (step: RunbookStep) => void;
  isRollback?: boolean;
}) {
  const t = useTranslations("runbooks.editor");
  const locale = useLocale() as Locale;
  const id = useId();
  const label = (n: Names) => n[locale] ?? n.en ?? n.ar ?? "";
  const set = (change: Partial<RunbookStep>) => onChange({ ...step, ...change });
  const connector = (connectorId: string | undefined) => parts.connectors.find((c) => c.id === connectorId);
  const operationSelect = (text: string, connectorId: string | undefined, value: string | null | undefined, change: (key: string) => void, optional = false) => (
    <Labelled label={text}>
      <select className={fieldInput} value={value ?? ""} onChange={(e) => change(e.target.value)}>
        <option value="">{optional ? t("none") : t("choose")}</option>
        {connector(connectorId)?.operations.map((o) => <option key={o.key} value={o.key}>{label(o.name) || o.key} ({o.method})</option>)}
      </select>
    </Labelled>
  );
  const connectorSelect = (value: string | undefined, change: (connectorId: string) => void) => (
    <Labelled label={t("connector")}>
      <select className={fieldInput} value={value ?? ""} onChange={(e) => change(e.target.value)}>
        <option value="">{t("choose")}</option>
        {parts.connectors.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
      </select>
    </Labelled>
  );
  const inputKeys = inputKeysOf(step, parts);
  const outputKeys = outputKeysOf(step, parts);
  const calls = step.type === "Script" || step.type === "Connector" || step.type === "Mcp" || step.type === "Automation";

  return (
    <div className="space-y-3">
      <BilingualInputs id={`${id}-name`} label={t("stepName")} en={pair(step.name).en} ar={pair(step.name).ar} maxLength={150} onChange={(n) => set({ name: names(n) })} />
      <div className="grid gap-3 sm:grid-cols-2">
        {step.type === "Script" && (
          <Labelled label={t("script")} hint={t("scriptHint")}>
            <select className={fieldInput} value={step.script?.scriptId ?? ""} onChange={(e) => set({ script: e.target.value ? { scriptId: e.target.value } : null })}>
              <option value="">{t("choose")}</option>
              {parts.scripts.map((s) => <option key={s.id} value={s.id}>{label(s.name) || s.key}</option>)}
            </select>
          </Labelled>
        )}
        {step.type === "Connector" && (
          <>
            {connectorSelect(step.connector?.connectorId, (connectorId) => set({ connector: connectorId ? { connectorId, operation: "" } : null }))}
            {operationSelect(t("operation"), step.connector?.connectorId, step.connector?.operation, (operation) => step.connector && set({ connector: { connectorId: step.connector.connectorId, operation } }))}
          </>
        )}
        {step.type === "Mcp" && (
          <Labelled label={t("tool")}>
            <select className={fieldInput} value={step.mcp ? `${step.mcp.serverId}/${step.mcp.tool}` : ""} onChange={(e) => {
              const at = e.target.value.indexOf("/");
              set({ mcp: at > 0 ? { serverId: e.target.value.slice(0, at), tool: e.target.value.slice(at + 1) } : null });
            }}>
              <option value="">{t("choose")}</option>
              {parts.mcpServers.map((s) => (
                <optgroup key={s.id} label={s.name}>
                  {s.tools.map((tool) => <option key={tool.name} value={`${s.id}/${tool.name}`}>{tool.title ?? tool.name}{tool.changesData ? ` (${t("changesData")})` : ""}</option>)}
                </optgroup>
              ))}
            </select>
          </Labelled>
        )}
        {step.type === "Automation" && (() => {
          const job = step.automation;
          const change = (c: Partial<NonNullable<RunbookStep["automation"]>>) =>
            set({ automation: { ...{ connectorId: "", start: "", status: "", statusResult: "status", succeeded: [], failed: [], pollSeconds: 15 }, ...job, ...c, pin: undefined } });
          return (
            <>
              {connectorSelect(job?.connectorId, (connectorId) => change({ connectorId, start: "", status: "", output: null }))}
              {operationSelect(t("startOperation"), job?.connectorId, job?.start, (start) => change({ start }))}
              {operationSelect(t("statusOperation"), job?.connectorId, job?.status, (status) => change({ status }))}
              {operationSelect(t("outputOperation"), job?.connectorId, job?.output, (output) => change({ output: output || null }), true)}
              <Labelled label={t("statusResult")}>
                <input className={fieldInput} dir="ltr" value={job?.statusResult ?? "status"} maxLength={40} onChange={(e) => change({ statusResult: e.target.value.trim() })} />
              </Labelled>
              <Labelled label={t("pollSeconds")}>
                <input type="number" min={5} max={600} className={fieldInput} value={job?.pollSeconds ?? 15} onChange={(e) => change({ pollSeconds: Number(e.target.value) })} />
              </Labelled>
              <Labelled label={t("succeededStates")} hint={t("statesHint")}>
                <input className={fieldInput} dir="ltr" defaultValue={(job?.succeeded ?? []).join(", ")} onBlur={(e) => change({ succeeded: list(e.target.value) })} />
              </Labelled>
              <Labelled label={t("failedStates")} hint={t("statesHint")}>
                <input className={fieldInput} dir="ltr" defaultValue={(job?.failed ?? []).join(", ")} onBlur={(e) => change({ failed: list(e.target.value) })} />
              </Labelled>
            </>
          );
        })()}
        {step.type === "Wait" && (
          <Labelled label={t("waitSeconds")}>
            <input type="number" min={1} max={86400} className={fieldInput} value={step.waitSeconds ?? ""} onChange={(e) => set({ waitSeconds: e.target.value ? Number(e.target.value) : null })} />
          </Labelled>
        )}
      </div>
      {step.type === "Confirm" && (
        <BilingualInputs id={`${id}-message`} label={t("message")} en={pair(step.message).en} ar={pair(step.message).ar} maxLength={500} onChange={(n) => set({ message: names(n) })} />
      )}
      {step.type === "Check" && step.check && (
        <>
          <ConditionEditor legend={t("checkThat")} value={step.check.condition} sources={checkSources} onChange={(condition) => set({ check: { ...step.check!, condition } })} />
          <div className="grid gap-3 sm:grid-cols-2">
            <Labelled label={t("attempts")}>
              <input type="number" min={1} max={60} className={fieldInput} value={step.check.attempts} onChange={(e) => set({ check: { ...step.check!, attempts: Number(e.target.value) } })} />
            </Labelled>
            <Labelled label={t("delaySeconds")}>
              <input type="number" min={5} max={3600} className={fieldInput} value={step.check.delaySeconds} onChange={(e) => set({ check: { ...step.check!, delaySeconds: Number(e.target.value) } })} />
            </Labelled>
          </div>
        </>
      )}
      {inputKeys.length > 0 && (
        <fieldset className="space-y-2">
          <legend className="text-sm font-semibold">{t("given")}</legend>
          {inputKeys.map((key) => (
            <Labelled key={key} label={key}>
              <input className={fieldInput} dir="auto" value={step.inputs?.[key] ?? ""} maxLength={2000} aria-describedby={`${id}-placeholders`}
                onChange={(e) => set({ inputs: { ...step.inputs, [key]: e.target.value } })} />
            </Labelled>
          ))}
        </fieldset>
      )}
      {(inputKeys.length > 0 || step.type === "Confirm" || step.type === "Check") && (
        <details className="text-sm">
          <summary className="cursor-pointer font-semibold">{t("placeholders")}</summary>
          <p id={`${id}-placeholders`} className="mt-1">{t("placeholdersHint")} <bdi dir="ltr" className="font-mono">{placeholders.map((p) => `{{${p}}}`).join("  ")}</bdi></p>
        </details>
      )}
      {calls && !isRollback && (
        <>
          <label className="flex min-h-6 items-center gap-2">
            <input type="checkbox" className="size-5" checked={!!step.failWhen} onChange={(e) => set({ failWhen: e.target.checked ? { source: outputKeys[0] ?? "", operator: "Equals", value: "" } : null })} />
            <span>{t("failWhen")}</span>
          </label>
          {step.failWhen && <ConditionEditor legend={t("failWhenLegend")} value={step.failWhen} sources={outputKeys} onChange={(failWhen) => set({ failWhen })} />}
          {outputKeys.length > 0 && (
            <details className="text-sm">
              <summary className="cursor-pointer font-semibold">{t("sampleOutput")}</summary>
              <p className="my-1 text-ink-muted">{t("sampleHint")}</p>
              <div className="grid gap-2 sm:grid-cols-2">
                {outputKeys.map((key) => (
                  <Labelled key={key} label={key}>
                    <input className={fieldInput} dir="auto" value={step.sampleOutput?.[key] ?? ""} maxLength={2000} onChange={(e) => {
                      const next = { ...step.sampleOutput, [key]: e.target.value };
                      if (!e.target.value) delete next[key];
                      set({ sampleOutput: next });
                    }} />
                  </Labelled>
                ))}
              </div>
            </details>
          )}
        </>
      )}
    </div>
  );
}

/**
 * The step editor of a runbook's draft (module 29, task R1; runbooks.manage): what it may act on,
 * its inputs, its steps as a form with move buttons (keyboard and screen reader friendly, moves
 * announced), and whether it changes systems. An unfinished draft can be saved; what still stops
 * it is listed.
 */
export function RunbookEditor({ runbook, parts, classes, groups, triggerChoices, csrfToken, onSaved }: {
  runbook: Runbook;
  parts: RunbookParts;
  classes: Choice[];
  groups: Choice[];
  /** Task R2: what triggers can name. */
  triggerChoices?: TriggerChoices;
  csrfToken: string;
  onSaved: (runbook: Runbook) => void;
}) {
  const t = useTranslations("runbooks.editor");
  const tRunbooks = useTranslations("runbooks");
  const locale = useLocale() as Locale;
  const confirm = useConfirm();
  const errorOf = useRunbookError();
  const id = useId();
  const [saved, setSaved] = useState(() => draftOf(runbook.draft ?? runbook.current));
  const [draft, setDraft] = useState(saved);
  const [version, setVersion] = useState(0);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ ok: boolean; text: string } | null>(null);
  const [announcement, setAnnouncement] = useState("");
  const [query, setQuery] = useState("");
  const [found, setFound] = useState<ItemRef[]>([]);
  const [type, setType] = useState<StepType>("Script");
  const stepsRef = useRef<HTMLOListElement>(null);
  const label = (n: Names) => n[locale] ?? n.en ?? n.ar ?? "";
  const set = (change: Partial<Draft>) => {
    setDraft((d) => ({ ...d, ...change }));
    setMessage(null);
  };
  const setStep = (index: number, step: RunbookStep) => set({ steps: draft.steps.map((s, i) => (i === index ? step : s)) });
  const dirty = JSON.stringify(draft) !== JSON.stringify(saved);
  const problems = runbook.draft?.problems ?? [];

  function move(index: number, by: -1 | 1) {
    const steps = moveStep(draft.steps, index, by);
    if (steps === draft.steps) return;
    set({ steps });
    setAnnouncement(t("moved", { name: label(draft.steps[index]!.name) || draft.steps[index]!.key, position: index + by + 1, total: steps.length }));
    // Focus stays with the step that moved.
    requestAnimationFrame(() => stepsRef.current?.querySelector<HTMLButtonElement>(`[data-move="${draft.steps[index]!.key}:${by}"]:not(:disabled), [data-move="${draft.steps[index]!.key}:${-by}"]`)?.focus());
  }

  async function search() {
    if (!query.trim()) return;
    try {
      const page = await getJson<{ items: ItemRef[] }>(`/v1/cmdb/items?${new URLSearchParams({ q: query.trim(), pageSize: "10" })}`);
      setFound(page.items.map((i) => ({ id: i.id, number: i.number, name: i.name })));
    } catch {
      setFound([]);
    }
  }

  async function save(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    try {
      const next = await putJson<Runbook>(`/v1/runbooks/${runbook.id}/draft`, {
        classIds: draft.classIds, configurationItemIds: draft.items.map((i) => i.id), groupIds: draft.groupIds, inputs: draft.inputs, steps: draft.steps,
        changesSystems: draft.changesSystems, changeTemplateId: draft.changesSystems && draft.changeTemplateId ? draft.changeTemplateId : null, proposedRisk: draft.proposedRisk,
        // Left out while it only holds the defaults.
        automatic: JSON.stringify(draft.automatic) === JSON.stringify(automaticDefault) ? null : draft.automatic,
      }, csrfToken);
      const now = draftOf(next.draft);
      setSaved(now);
      setDraft(now);
      setMessage({ ok: true, text: next.draft?.problems.length ? t("savedWithProblems", { count: next.draft.problems.length }) : t("saved") });
      onSaved(next);
    } catch (e) {
      setMessage({ ok: false, text: errorOf(e instanceof ApiError ? e.code : null) });
    } finally {
      setBusy(false);
    }
  }

  async function discard() {
    if (!(await confirm({ title: t("discardDraft"), description: t("discardHelp") }))) return;
    try {
      await deleteRequest(`/v1/runbooks/${runbook.id}/draft`, csrfToken);
      const next = await getJson<Runbook>(`/v1/runbooks/${runbook.id}`);
      const now = draftOf(next.current);
      setSaved(now);
      setDraft(now);
      setVersion((v) => v + 1);
      onSaved(next);
    } catch (e) {
      setMessage({ ok: false, text: errorOf(e instanceof ApiError ? e.code : null) });
    }
  }

  const problemText = (p: RunbookProblem) => (tRunbooks.has(`problems.${p.code}`) ? tRunbooks(`problems.${p.code}`) : p.code);
  const problemList = (step: string | null) => {
    const own = problems.filter((p) => (step === null ? !draft.steps.some((s) => s.key === p.step) : p.step === step));
    return own.length === 0 ? null : (
      <ul className="space-y-1 text-sm text-bad">
        {own.map((p, i) => <li key={i}>{problemText(p)}{p.detail && <> <bdi dir="ltr">({p.detail})</bdi></>}</li>)}
      </ul>
    );
  };

  return (
    <form key={version} onSubmit={save} noValidate className="space-y-(--space-gap)" data-testid="runbook-editor">
      <p role="status" aria-live="polite" className="sr-only">{announcement}</p>
      {problems.length > 0 && (
        <div className="space-y-1" data-testid="runbook-problems">
          <p className="font-semibold">{t("problemsTitle", { count: problems.length })}</p>
          {problemList(null)}
        </div>
      )}
      <SectionCard title={t("targets")} id={`${id}-targets`}>
        <div className="space-y-3">
          <p className="text-sm text-ink-muted">{t("targetsHint")}</p>
          <div className="grid gap-3 sm:grid-cols-2">
            <Labelled label={t("classes")} hint={t("multipleHint")}>
              <select multiple className={`${fieldInput} min-h-32`} value={draft.classIds} onChange={(e) => set({ classIds: [...e.target.selectedOptions].map((o) => o.value) })}>
                {classes.map((c) => <option key={c.id} value={c.id}>{label(c.name)}</option>)}
              </select>
            </Labelled>
            <Labelled label={t("groups")} hint={t("groupsHint")}>
              <select multiple className={`${fieldInput} min-h-32`} value={draft.groupIds} onChange={(e) => set({ groupIds: [...e.target.selectedOptions].map((o) => o.value) })}>
                {groups.map((g) => <option key={g.id} value={g.id}>{label(g.name)}</option>)}
              </select>
            </Labelled>
          </div>
          <fieldset className="space-y-2">
            <legend className="text-sm font-semibold">{t("items")}</legend>
            {draft.items.length > 0 && (
              <ul className="flex flex-wrap gap-2">
                {draft.items.map((i) => (
                  <li key={i.id}><button type="button" className={smallButton} onClick={() => set({ items: draft.items.filter((x) => x.id !== i.id) })}>{t("removeItem", { name: `${i.number} ${i.name}` })}</button></li>
                ))}
              </ul>
            )}
            <div className="flex flex-wrap items-end gap-2">
              <Labelled label={t("findItem")}>
                <input type="search" className={fieldInput} value={query} onChange={(e) => setQuery(e.target.value)}
                  onKeyDown={(e) => { if (e.key === "Enter") { e.preventDefault(); void search(); } }} />
              </Labelled>
              <button type="button" className={secondaryButton} onClick={() => void search()}>{t("search")}</button>
            </div>
            {found.length > 0 && (
              <ul className="flex flex-wrap gap-2" aria-label={t("found")}>
                {found.filter((f) => !draft.items.some((i) => i.id === f.id)).map((f) => (
                  <li key={f.id}><button type="button" className={smallButton} onClick={() => set({ items: [...draft.items, f] })}>{t("addItem", { name: `${f.number} ${f.name}` })}</button></li>
                ))}
              </ul>
            )}
          </fieldset>
        </div>
      </SectionCard>

      <SectionCard title={t("inputs")} id={`${id}-inputs`}>
        <div className="space-y-3">
          <p className="text-sm text-ink-muted">{t("inputsHint")}</p>
          {draft.inputs.map((input, i) => {
            const change = (c: Partial<RunbookInput>) => set({ inputs: draft.inputs.map((x, n) => (n === i ? { ...x, ...c } : x)) });
            return (
              <fieldset key={i} className="space-y-2 rounded-card border border-line p-3">
                <legend className="px-1 text-sm font-semibold">{t("inputNumber", { number: i + 1 })}</legend>
                <div className="grid gap-2 sm:grid-cols-3">
                  <Labelled label={t("key")}><input className={fieldInput} dir="ltr" value={input.key} maxLength={40} onChange={(e) => change({ key: e.target.value.trim() })} /></Labelled>
                  <Labelled label={t("type")}>
                    <select className={fieldInput} value={input.type} onChange={(e) => change({ type: e.target.value as ScriptFieldType })}>
                      {fieldTypes.map((f) => <option key={f} value={f}>{t(`fieldTypes.${f}`)}</option>)}
                    </select>
                  </Labelled>
                  <Labelled label={t("default")}><input className={fieldInput} dir="auto" value={input.default ?? ""} maxLength={2000} onChange={(e) => change({ default: e.target.value || null })} /></Labelled>
                </div>
                <BilingualInputs id={`${id}-input-${i}`} label={t("inputLabel")} en={pair(input.label).en} ar={pair(input.label).ar} onChange={(n) => change({ label: names(n) })} />
                <div className="flex flex-wrap items-center gap-3">
                  <label className="flex min-h-6 items-center gap-2"><input type="checkbox" className="size-5" checked={input.required} onChange={(e) => change({ required: e.target.checked })} />{t("inputRequired")}</label>
                  <button type="button" className={smallButton} onClick={() => set({ inputs: draft.inputs.filter((_, n) => n !== i) })}>{t("removeInput", { number: i + 1 })}</button>
                </div>
              </fieldset>
            );
          })}
          <button type="button" className={secondaryButton} onClick={() => set({ inputs: [...draft.inputs, { key: `value${draft.inputs.length + 1}`, label: { en: null, ar: null }, type: "Text", required: false }] })}>{t("addInput")}</button>
        </div>
      </SectionCard>

      <SectionCard title={tRunbooks("steps")} id={`${id}-steps`}>
        <div className="space-y-4">
          {draft.steps.length === 0 && <p className="text-ink-muted">{t("noSteps")}</p>}
          <ol ref={stepsRef} className="space-y-4">
            {draft.steps.map((step, i) => {
              const placeholders = placeholdersFor(draft.steps, i, draft.inputs, parts);
              const sources = ["alert.state", ...placeholders.filter((p) => p.startsWith("step."))];
              const title = label(step.name) || step.key;
              return (
                <li key={`${step.key}-${i}`}>
                  <fieldset className="space-y-3 rounded-card border border-line p-3" data-testid={`step-${step.key}`}>
                    <legend className="px-1 font-semibold">{t("stepNumber", { number: i + 1 })} · {tRunbooks(`stepTypes.${step.type}`)}</legend>
                    <div className="flex flex-wrap items-center gap-2">
                      <button type="button" className={smallButton} data-move={`${step.key}:-1`} disabled={i === 0} aria-label={t("moveUp", { name: title })} onClick={() => move(i, -1)}><ArrowUp aria-hidden="true" className="size-4" /></button>
                      <button type="button" className={smallButton} data-move={`${step.key}:1`} disabled={i === draft.steps.length - 1} aria-label={t("moveDown", { name: title })} onClick={() => move(i, 1)}><ArrowDown aria-hidden="true" className="size-4" /></button>
                      <button type="button" className={smallButton} onClick={() => set({ steps: draft.steps.filter((_, n) => n !== i) })}>{t("removeStep", { name: title })}</button>
                    </div>
                    {problemList(step.key)}
                    <div className="grid gap-3 sm:grid-cols-2">
                      <Labelled label={t("key")} hint={t("keyHint")}><input className={fieldInput} dir="ltr" value={step.key} maxLength={40} onChange={(e) => setStep(i, { ...step, key: e.target.value.trim() })} /></Labelled>
                      {step.type !== "Wait" && (
                        <Labelled label={t("timeout")} hint={t("timeoutHint")}>
                          <input type="number" min={1} max={86400} className={fieldInput} value={step.timeoutSeconds ?? ""} onChange={(e) => setStep(i, { ...step, timeoutSeconds: e.target.value ? Number(e.target.value) : null })} />
                        </Labelled>
                      )}
                    </div>
                    <StepFields step={step} parts={parts} placeholders={placeholders} checkSources={sources} onChange={(s) => setStep(i, s)} />
                    {step.type !== "Wait" && (
                      <label className="flex min-h-6 items-center gap-2"><input type="checkbox" className="size-5" checked={step.continueOnFailure ?? false} onChange={(e) => setStep(i, { ...step, continueOnFailure: e.target.checked })} />{t("continueOnFailure")}</label>
                    )}
                    {step.type !== "Wait" && step.type !== "Check" && step.type !== "Confirm" && (
                      <>
                        <Labelled label={t("rollback")} hint={t("rollbackHint")}>
                          <select className={fieldInput} value={step.rollback?.type ?? ""} onChange={(e) => {
                            const rollback = e.target.value ? { ...newStep(e.target.value as StepType, []), key: step.key } : null;
                            setStep(i, { ...step, rollback });
                          }}>
                            <option value="">{t("none")}</option>
                            {(["Script", "Connector", "Mcp", "Automation"] as StepType[]).map((x) => <option key={x} value={x}>{tRunbooks(`stepTypes.${x}`)}</option>)}
                          </select>
                        </Labelled>
                        {step.rollback && (
                          <div className="border-s-2 border-line ps-3" role="group" aria-label={t("rollbackOf", { name: title })}>
                            <StepFields step={step.rollback} parts={parts} placeholders={[...placeholders, ...outputKeysOf(step, parts).map((k) => `step.${step.key}.${k}`)]} checkSources={[]} isRollback
                              onChange={(rollback) => setStep(i, { ...step, rollback })} />
                          </div>
                        )}
                      </>
                    )}
                  </fieldset>
                </li>
              );
            })}
          </ol>
          <div className="flex flex-wrap items-end gap-2">
            <Labelled label={t("newStepType")}>
              <select className={fieldInput} value={type} onChange={(e) => setType(e.target.value as StepType)}>
                {stepTypes.map((x) => <option key={x} value={x}>{tRunbooks(`stepTypes.${x}`)}</option>)}
              </select>
            </Labelled>
            <button type="button" className={secondaryButton} onClick={() => {
              set({ steps: [...draft.steps, newStep(type, draft.steps)] });
              setAnnouncement(t("added", { type: tRunbooks(`stepTypes.${type}`) }));
            }}>{t("addStep")}</button>
          </div>
        </div>
      </SectionCard>

      <SectionCard title={t("risk")} id={`${id}-risk`}>
        <div className="space-y-3">
          <label className="flex items-start gap-2">
            <input type="checkbox" className="mt-0.5 size-5" checked={draft.changesSystems} onChange={(e) => set({ changesSystems: e.target.checked })} />
            <span><span className="font-semibold">{tRunbooks("changesSystems")}</span><span className="block text-sm text-ink-muted">{t("changesSystemsHint")}</span></span>
          </label>
          <div className="grid gap-3 sm:grid-cols-2">
            {draft.changesSystems && (
              <Labelled label={t("changeTemplate")}>
                <select className={fieldInput} value={draft.changeTemplateId} onChange={(e) => set({ changeTemplateId: e.target.value })}>
                  <option value="">{t("choose")}</option>
                  {parts.changeTemplates.map((c) => <option key={c.id} value={c.id}>{label(c.name)}</option>)}
                </select>
              </Labelled>
            )}
            <Labelled label={t("proposedRisk")} hint={t("proposedRiskHint")}>
              <select className={fieldInput} value={draft.proposedRisk} onChange={(e) => set({ proposedRisk: e.target.value as Risk })}>
                {risks.map((r) => <option key={r} value={r}>{tRunbooks(`risk.${r}`)}</option>)}
              </select>
            </Labelled>
          </div>
        </div>
      </SectionCard>
      <AutomaticEditor value={draft.automatic} choices={triggerChoices ?? { sources: [], classes: [], services: [], categories: [] }} onChange={(automatic) => set({ automatic })} />
      <SaveBar dirty={dirty} busy={busy} saveLabel={t("saveDraft")} status={message?.text ?? null} statusTone={message ? (message.ok ? "ok" : "bad") : "muted"}
        onDiscard={() => { setDraft(saved); setVersion((v) => v + 1); setMessage(null); }}
        extra={runbook.draft && !dirty ? <button type="button" className={dangerButton} onClick={() => void discard()} disabled={busy}>{t("discardDraft")}</button> : undefined} />
    </form>
  );
}
