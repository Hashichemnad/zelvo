"use client";

import { useId, useState, type FormEvent } from "react";
import { useLocale, useTranslations } from "next-intl";
import { BilingualInputs, Localized, SaveStatusLine, smallButton, useSaver } from "@/components/directory/common";
import { cellClass, codeClass, dangerButton, inputClass, primaryButton, secondaryButton, tableClass } from "@/components/settings/integrations/ui";
import { deleteRequest, getJson, patchJson, postJson, putJson } from "@/lib/client-api";
import { formatDateTime, formatNumber, type DateDisplayOptions } from "@/lib/format";
import {
  fieldsProblem,
  parseHosts,
  parseInput,
  secretNamePattern,
  type ScheduleKind,
  type Script,
  type ScriptField,
  type ScriptFieldType,
  type ScriptOptions,
  type ScriptRun,
  type ScriptRunSummary,
  type ScriptVersion,
} from "@/lib/scripts";
import { useConfirm } from "@/components/ui/useConfirm";

const fieldTypes: ScriptFieldType[] = ["Text", "Number", "Boolean", "Json"];
const scheduleKinds: ScheduleKind[] = ["None", "Minutes", "Daily", "Weekly", "Monthly"];
const monoClass = `${inputClass} font-mono text-sm`;

interface DraftState {
  code: string;
  inputs: ScriptField[];
  outputs: ScriptField[];
  hosts: string;
  roleId: string;
  scopes: string[];
  timeoutSeconds: string;
}

function draftOf(version: ScriptVersion | null, fallbackRole: string): DraftState {
  return {
    code: version?.code ?? "",
    inputs: version?.inputs ?? [],
    outputs: version?.outputs ?? [],
    hosts: (version?.hosts ?? []).join("\n"),
    roleId: version?.roleId ?? fallbackRole,
    scopes: version?.scopes ?? [],
    timeoutSeconds: String(version?.timeoutSeconds ?? 5),
  };
}

/** Inputs or outputs of a script: key, type, label in both languages and, for inputs, required. */
function FieldsEditor({ id, legend, fields, withRequired, onChange }: { id: string; legend: string; fields: ScriptField[]; withRequired: boolean; onChange: (f: ScriptField[]) => void }) {
  const t = useTranslations("scripts");
  const set = (i: number, change: Partial<ScriptField>) => onChange(fields.map((f, n) => (n === i ? { ...f, ...change } : f)));
  return (
    <fieldset className="space-y-2">
      <legend className="font-semibold">{legend}</legend>
      {fields.length === 0 ? <p className="text-sm">{t("noFields")}</p> : null}
      {fields.map((field, i) => (
        <div key={i} className="grid gap-2 rounded border border-line p-2 sm:grid-cols-2">
          <div>
            <label htmlFor={`${id}-${i}-key`} className="block text-sm">{t("fieldKey")}</label>
            <input id={`${id}-${i}-key`} dir="ltr" lang="en" value={field.key} maxLength={40} onChange={(e) => set(i, { key: e.target.value.trim() })} className={inputClass} />
          </div>
          <div>
            <label htmlFor={`${id}-${i}-type`} className="block text-sm">{t("fieldType")}</label>
            <select id={`${id}-${i}-type`} value={field.type} onChange={(e) => set(i, { type: e.target.value as ScriptFieldType })} className={inputClass}>
              {fieldTypes.map((type) => <option key={type} value={type}>{t(`fieldTypes.${type}`)}</option>)}
            </select>
          </div>
          <div>
            <label htmlFor={`${id}-${i}-en`} className="block text-sm">{t("labelEnglish")}</label>
            <input id={`${id}-${i}-en`} lang="en" dir="ltr" value={field.label.en ?? ""} maxLength={200} onChange={(e) => set(i, { label: { ...field.label, en: e.target.value || null } })} className={inputClass} />
          </div>
          <div>
            <label htmlFor={`${id}-${i}-ar`} className="block text-sm">{t("labelArabic")}</label>
            <input id={`${id}-${i}-ar`} lang="ar" dir="rtl" value={field.label.ar ?? ""} maxLength={200} onChange={(e) => set(i, { label: { ...field.label, ar: e.target.value || null } })} className={inputClass} />
          </div>
          <div className="flex flex-wrap items-center gap-3 sm:col-span-2">
            {withRequired ? (
              <label className="flex items-center gap-2 text-sm">
                <input type="checkbox" checked={field.required} onChange={(e) => set(i, { required: e.target.checked })} />
                {t("required")}
              </label>
            ) : null}
            <button type="button" className={smallButton} onClick={() => onChange(fields.filter((_, n) => n !== i))}>
              {t("removeField", { key: field.key || "—" })}
            </button>
          </div>
        </div>
      ))}
      <button type="button" className={smallButton} onClick={() => onChange([...fields, { key: `field${fields.length + 1}`, type: "Text", required: false, label: { en: null, ar: null } }])}>
        {t("addField")}
      </button>
    </fieldset>
  );
}

/** One run: status, code, output and the script's log (stored masked). */
export function RunView({ run, display }: { run: ScriptRun; display: DateDisplayOptions }) {
  const t = useTranslations("scripts");
  return (
    <div className="space-y-2 rounded border border-line p-(--space-card) bg-surface shadow-card" aria-live="polite">
      <p className={run.status === "Succeeded" ? "font-semibold text-ok" : "font-semibold text-bad"}>
        {t(`runStatus.${run.status}`)}
        {run.code ? <> — <span dir="ltr" lang="en">{run.code}</span></> : null}
      </p>
      <p className="text-sm">
        {t("runFacts", {
          trigger: t(`triggers.${run.trigger}`),
          duration: formatNumber(run.durationMs ?? 0, display.locale, display.digits),
          calls: formatNumber(run.hostCalls ?? 0, display.locale, display.digits),
        })}
        {run.dryRun ? ` ${t("dryRunNote")}` : ""}
      </p>
      {run.error ? <p className="text-bad" dir="ltr" lang="en">{run.error}</p> : null}
      {run.output ? (
        <div>
          <h5 className="font-semibold">{t("output")}</h5>
          <code className={codeClass} dir="ltr" lang="en">{JSON.stringify(run.output, null, 2)}</code>
        </div>
      ) : null}
      <div>
        <h5 className="font-semibold">{t("log")}</h5>
        {run.log.length === 0 ? <p className="text-sm">{t("logEmpty")}</p> : (
          <ol className="space-y-1 text-sm" dir="ltr" lang="en">
            {run.log.map((entry, i) => (
              <li key={i}><span className="font-semibold">{entry.level}</span> +{entry.atMs} ms: {entry.message}</li>
            ))}
          </ol>
        )}
      </div>
      <p className="text-sm">{formatDateTime(new Date(run.createdAt), display)}</p>
    </div>
  );
}

/**
 * Settings → Scripts → one script (task X1): its details and schedule, the approved version, the
 * draft (code, inputs, outputs, approved hosts, role, scopes, time limit), approval by someone
 * else (four-eyes), test runs that change nothing, "Run now", secrets and the run history.
 */
export function ScriptEditor({ initial, options, canApprove, csrfToken, display }: {
  initial: Script;
  options: ScriptOptions;
  canApprove: boolean;
  csrfToken: string;
  display: DateDisplayOptions;
}) {
  const confirm = useConfirm();
  const t = useTranslations("scripts");
  const locale = useLocale() as "en" | "ar";
  const id = useId();
  const [script, setScript] = useState(initial);
  const fallbackRole = options.roles.find((r) => r.key === "agent")?.id ?? options.roles[0]?.id ?? "";
  const [draft, setDraft] = useState<DraftState>(draftOf(initial.draft ?? initial.current, fallbackRole));
  const [details, setDetails] = useState({ name: { en: initial.name.en ?? "", ar: initial.name.ar ?? "" }, description: { en: initial.description.en ?? "", ar: initial.description.ar ?? "" } });
  const [schedule, setSchedule] = useState({ kind: initial.schedule.kind, every: String(initial.schedule.every ?? 60), time: initial.schedule.time ?? "07:00", day: String(initial.schedule.day ?? 1), input: JSON.stringify(initial.schedule.input ?? {}, null, 2) });
  const [testInput, setTestInput] = useState("{}");
  const [runInput, setRunInput] = useState("{}");
  const [lastRun, setLastRun] = useState<ScriptRun | null>(null);
  const [runs, setRuns] = useState<ScriptRunSummary[] | null>(null);
  const [shownRun, setShownRun] = useState<ScriptRun | null>(null);
  const [secret, setSecret] = useState({ name: "", value: "" });
  const [problem, setProblem] = useState<string | null>(null);
  const detailsSaver = useSaver();
  const draftSaver = useSaver();
  const approveSaver = useSaver();
  const runSaver = useSaver();
  const scheduleSaver = useSaver();
  const secretSaver = useSaver();
  const role = options.roles.find((r) => r.id === draft.roleId);
  const offeredScopes = options.scopes.filter((s) => role?.permissions.includes(s));
  const date = (value: string | null) => (value ? formatDateTime(new Date(value), display) : t("never"));

  async function reload() {
    const fresh = await getJson<Script>(`/v1/scripts/${script.id}`);
    setScript(fresh);
    return fresh;
  }

  async function saveDetails(event: FormEvent) {
    event.preventDefault();
    const saved = await detailsSaver.run(() =>
      patchJson<Script>(`/v1/scripts/${script.id}`, {
        name: { en: details.name.en.trim() || null, ar: details.name.ar.trim() || null },
        description: details.description.en.trim() || details.description.ar.trim() ? { en: details.description.en.trim() || null, ar: details.description.ar.trim() || null } : undefined,
      }, csrfToken, { "If-Match": script.etag }),
    );
    if (saved) setScript(saved);
  }

  async function setActive(active: boolean) {
    const saved = await detailsSaver.run(() => patchJson<Script>(`/v1/scripts/${script.id}`, { active }, csrfToken, { "If-Match": script.etag }));
    if (saved) setScript(saved);
  }

  async function saveDraft(event: FormEvent) {
    event.preventDefault();
    const hosts = parseHosts(draft.hosts);
    const timeout = Number(draft.timeoutSeconds);
    if (hosts === null || hosts.length > options.maxHosts) return setProblem("hosts");
    if (fieldsProblem(draft.inputs) || fieldsProblem(draft.outputs)) return setProblem("fields");
    if (!Number.isInteger(timeout) || timeout < 1 || timeout > options.maxTimeoutSeconds) return setProblem("timeout");
    setProblem(null);
    const saved = await draftSaver.run(() =>
      putJson<Script>(`/v1/scripts/${script.id}/draft`, {
        code: draft.code, inputs: draft.inputs, outputs: draft.outputs, hosts, roleId: draft.roleId,
        scopes: draft.scopes.filter((s) => offeredScopes.includes(s)), timeoutSeconds: timeout,
      }, csrfToken),
    );
    if (saved) setScript(saved);
  }

  async function discardDraft() {
    if (!(await confirm())) return;
    await draftSaver.run(() => deleteRequest(`/v1/scripts/${script.id}/draft`, csrfToken));
    const fresh = await reload();
    setDraft(draftOf(fresh.current, fallbackRole));
  }

  async function approve() {
    const saved = await approveSaver.run(() => postJson<Script>(`/v1/scripts/${script.id}/draft/approve`, undefined, csrfToken));
    if (saved) setScript(saved);
  }

  async function test(event: FormEvent) {
    event.preventDefault();
    const input = parseInput(testInput);
    if (!input) return setProblem("testInput");
    setProblem(null);
    const run = await runSaver.run(() => postJson<ScriptRun>(`/v1/scripts/${script.id}/test`, { input }, csrfToken));
    if (run) setLastRun(run);
  }

  async function runNow(event: FormEvent) {
    event.preventDefault();
    const input = parseInput(runInput);
    if (!input) return setProblem("runInput");
    setProblem(null);
    const run = await runSaver.run(() => postJson<ScriptRun>(`/v1/scripts/${script.id}/run`, { input }, csrfToken));
    if (run) setLastRun(run);
  }

  async function saveSchedule(event: FormEvent) {
    event.preventDefault();
    const input = parseInput(schedule.input);
    if (!input) return setProblem("scheduleInput");
    setProblem(null);
    const saved = await scheduleSaver.run(() =>
      patchJson<Script>(`/v1/scripts/${script.id}`, {
        schedule: { kind: schedule.kind, every: Number(schedule.every), time: schedule.time, day: Number(schedule.day), input },
      }, csrfToken, { "If-Match": script.etag }),
    );
    if (saved) setScript(saved);
  }

  async function saveSecret(event: FormEvent) {
    event.preventDefault();
    if (!secretNamePattern.test(secret.name) || !secret.value) return setProblem("secret");
    setProblem(null);
    const done = await secretSaver.run(async () => {
      await putJson<unknown>(`/v1/scripts/${script.id}/secrets/${secret.name}`, { value: secret.value }, csrfToken).catch((error: unknown) => {
        // 204 No Content has no JSON body; anything else is a real refusal.
        if (error instanceof SyntaxError) return;
        throw error;
      });
      return true;
    });
    if (done) {
      setSecret({ name: "", value: "" });
      await reload();
    }
  }

  async function removeSecret(name: string) {
    if (!(await confirm())) return;
    await secretSaver.run(() => deleteRequest(`/v1/scripts/${script.id}/secrets/${name}`, csrfToken));
    await reload();
  }

  async function loadRuns() {
    const page = await runSaver.run(() => getJson<{ items: ScriptRunSummary[] }>(`/v1/scripts/${script.id}/runs?pageSize=50`));
    if (page) setRuns(page.items);
  }

  async function showRun(runId: string) {
    const run = await runSaver.run(() => getJson<ScriptRun>(`/v1/script-runs/${runId}`));
    if (run) setShownRun(run);
  }

  const version = script.draft;
  return (
    <div className="space-y-8">
      <section aria-labelledby={`${id}-details`} className="space-y-3">
        <h3 id={`${id}-details`} className="text-xl font-semibold">{t("details")}</h3>
        <p>
          <span dir="ltr" lang="en">{script.key}</span> · {script.active ? t("active") : t("inactive")}
          {script.current ? ` · ${t("approvedVersion", { number: script.current.number })}` : ` · ${t("notApproved")}`}
          {script.appId ? ` · ${t("fromApp")}` : ""}
        </p>
        <form onSubmit={saveDetails} className="max-w-2xl space-y-3">
          <BilingualInputs id={`${id}-name`} label={t("name")} en={details.name.en} ar={details.name.ar} onChange={(name) => setDetails({ ...details, name })} />
          <BilingualInputs id={`${id}-description`} label={t("description")} en={details.description.en} ar={details.description.ar} maxLength={1000}
            onChange={(description) => setDetails({ ...details, description })} />
          <div className="flex flex-wrap gap-2">
            <button type="submit" className={secondaryButton} disabled={detailsSaver.busy}>{t("saveDetails")}</button>
            <button type="button" className={script.active ? dangerButton : secondaryButton} onClick={() => setActive(!script.active)} disabled={detailsSaver.busy}>
              {script.active ? t("deactivate") : t("activate")}
            </button>
          </div>
          <SaveStatusLine status={detailsSaver.status} />
        </form>
      </section>

      {script.current ? (
        <section aria-labelledby={`${id}-current`} className="space-y-2 rounded-card border border-line p-(--space-card) bg-surface shadow-card">
          <h3 id={`${id}-current`} className="text-xl font-semibold">{t("currentTitle", { number: script.current.number })}</h3>
          <p className="text-sm">
            {t("approvedBy", { name: script.current.approvedBy ?? "—", at: date(script.current.approvedAt) })}
            {script.current.source === "AppPackage" ? ` ${t("approvedWithPackage")}` : ""}
          </p>
          <p className="text-sm">{t("actsAs")} <Localized text={script.current.roleName} locale={locale} /> — {script.current.scopes.length === 0 ? t("noScopes") : <span dir="ltr" lang="en">{script.current.scopes.join(", ")}</span>}</p>
          <p className="text-sm">{t("hosts")}: {script.current.hosts.length === 0 ? t("noHosts") : <span dir="ltr" lang="en">{script.current.hosts.join(", ")}</span>}</p>
          <form onSubmit={runNow} className="space-y-2">
            <label htmlFor={`${id}-run-input`} className="block font-semibold">{t("runInput")}</label>
            <textarea id={`${id}-run-input`} rows={4} dir="ltr" lang="en" spellCheck={false} value={runInput} onChange={(e) => setRunInput(e.target.value)} className={monoClass} aria-describedby={`${id}-run-help`} />
            <p id={`${id}-run-help`} className="text-sm">{t("runHelp")}</p>
            <button type="submit" className={secondaryButton} disabled={runSaver.busy || !script.active}>{t("runNow")}</button>
          </form>
        </section>
      ) : null}

      <section aria-labelledby={`${id}-draft`} className="space-y-3">
        <h3 id={`${id}-draft`} className="text-xl font-semibold">{version ? t("draftTitle", { number: version.number }) : t("newDraftTitle")}</h3>
        {version ? <p className="text-sm">{t("draftBy", { name: version.updatedBy ?? version.createdBy ?? "—", at: date(version.updatedAt) })}</p> : <p className="text-sm">{t("newDraftIntro")}</p>}
        <form onSubmit={saveDraft} className="space-y-4" noValidate>
          <div className="space-y-1">
            <label htmlFor={`${id}-code`} className="block font-semibold">{t("code")}</label>
            <p id={`${id}-code-help`} className="text-sm">
              {t("codeHelp")} <a href="/bff/api/v1/scripts/types" download="zelvo-scripts.d.ts" className="underline">{t("typesLink")}</a>
            </p>
            <textarea id={`${id}-code`} rows={18} dir="ltr" lang="en" spellCheck={false} autoCapitalize="off" autoCorrect="off" value={draft.code}
              onChange={(e) => setDraft({ ...draft, code: e.target.value })} className={monoClass} aria-describedby={`${id}-code-help`} />
          </div>
          <FieldsEditor id={`${id}-inputs`} legend={t("inputs")} fields={draft.inputs} withRequired onChange={(inputs) => setDraft({ ...draft, inputs })} />
          <FieldsEditor id={`${id}-outputs`} legend={t("outputs")} fields={draft.outputs} withRequired={false} onChange={(outputs) => setDraft({ ...draft, outputs })} />
          <div className="space-y-1">
            <label htmlFor={`${id}-hosts`} className="block font-semibold">{t("hosts")}</label>
            <textarea id={`${id}-hosts`} rows={3} dir="ltr" lang="en" spellCheck={false} value={draft.hosts} onChange={(e) => setDraft({ ...draft, hosts: e.target.value })}
              className={monoClass} aria-describedby={`${id}-hosts-help`} aria-invalid={problem === "hosts"} />
            <p id={`${id}-hosts-help`} className="text-sm">{t("hostsHelp", { max: options.maxHosts })}</p>
          </div>
          <div className="grid gap-3 sm:grid-cols-2">
            <div className="space-y-1">
              <label htmlFor={`${id}-role`} className="block font-semibold">{t("role")}</label>
              <select id={`${id}-role`} value={draft.roleId} onChange={(e) => setDraft({ ...draft, roleId: e.target.value, scopes: [] })} className={inputClass}>
                {options.roles.map((r) => <option key={r.id} value={r.id}>{r.name[locale] ?? r.name.en ?? r.key}</option>)}
              </select>
            </div>
            <div className="space-y-1">
              <label htmlFor={`${id}-timeout`} className="block font-semibold">{t("timeout")}</label>
              <input id={`${id}-timeout`} type="number" inputMode="numeric" min={1} max={options.maxTimeoutSeconds} value={draft.timeoutSeconds}
                onChange={(e) => setDraft({ ...draft, timeoutSeconds: e.target.value })} className={inputClass} aria-describedby={`${id}-timeout-help`} />
              <p id={`${id}-timeout-help`} className="text-sm">{t("timeoutHelp", { max: options.maxTimeoutSeconds })}</p>
            </div>
          </div>
          <fieldset className="space-y-1">
            <legend className="font-semibold">{t("scopes")}</legend>
            <p className="text-sm">{t("scopesHelp")}</p>
            {offeredScopes.length === 0 ? <p className="text-sm">{t("roleHasNoScopes")}</p> : (
              <ul className="grid gap-1 sm:grid-cols-2">
                {offeredScopes.map((scope) => (
                  <li key={scope}>
                    <label className="flex min-h-[24px] items-center gap-2 text-sm">
                      <input type="checkbox" checked={draft.scopes.includes(scope)}
                        onChange={(e) => setDraft({ ...draft, scopes: e.target.checked ? [...draft.scopes, scope] : draft.scopes.filter((s) => s !== scope) })} />
                      <span dir="ltr" lang="en">{scope}</span>
                    </label>
                  </li>
                ))}
              </ul>
            )}
          </fieldset>
          {problem ? <p role="alert" className="text-bad">{t(`problems.${problem}`)}</p> : null}
          <div className="flex flex-wrap gap-2">
            <button type="submit" className={primaryButton} disabled={draftSaver.busy}>{t("saveDraft")}</button>
            {version ? <button type="button" className={dangerButton} onClick={discardDraft} disabled={draftSaver.busy}>{t("discardDraft")}</button> : null}
          </div>
          <SaveStatusLine status={draftSaver.status} />
        </form>
        {version ? (
          <div className="space-y-2 rounded-card border border-line p-(--space-card) bg-surface shadow-card">
            <h4 className="font-semibold">{t("approvalTitle")}</h4>
            {version.problems.length > 0 ? (
              <ul className="list-disc ps-5 text-bad" dir="ltr" lang="en">{version.problems.map((p) => <li key={p}>{p}</li>)}</ul>
            ) : null}
            {version.canApprove ? (
              <button type="button" className={primaryButton} onClick={approve} disabled={approveSaver.busy || version.problems.length > 0}>{t("approve")}</button>
            ) : (
              <p className="text-sm">{canApprove ? t("fourEyes") : t("needsApprover")}</p>
            )}
            <SaveStatusLine status={approveSaver.status} />
          </div>
        ) : null}
      </section>

      <section aria-labelledby={`${id}-test`} className="space-y-3">
        <h3 id={`${id}-test`} className="text-xl font-semibold">{t("testTitle")}</h3>
        <p className="text-sm">{t("testIntro")}</p>
        <form onSubmit={test} className="space-y-2">
          <label htmlFor={`${id}-test-input`} className="block font-semibold">{t("testInput")}</label>
          <textarea id={`${id}-test-input`} rows={5} dir="ltr" lang="en" spellCheck={false} value={testInput} onChange={(e) => setTestInput(e.target.value)} className={monoClass} />
          <button type="submit" className={secondaryButton} disabled={runSaver.busy || (!script.draft && !script.current)}>{t("testRun")}</button>
        </form>
        <SaveStatusLine status={runSaver.status} />
        {lastRun ? <RunView run={lastRun} display={display} /> : null}
      </section>

      <section aria-labelledby={`${id}-schedule`} className="space-y-3">
        <h3 id={`${id}-schedule`} className="text-xl font-semibold">{t("schedule")}</h3>
        {script.schedule.nextRunAt ? <p className="text-sm">{t("nextRun", { at: date(script.schedule.nextRunAt) })}</p> : null}
        <form onSubmit={saveSchedule} className="max-w-2xl space-y-3">
          <div className="grid gap-3 sm:grid-cols-3">
            <div className="space-y-1">
              <label htmlFor={`${id}-kind`} className="block font-semibold">{t("scheduleKind")}</label>
              <select id={`${id}-kind`} value={schedule.kind} onChange={(e) => setSchedule({ ...schedule, kind: e.target.value as ScheduleKind })} className={inputClass}>
                {scheduleKinds.map((k) => <option key={k} value={k}>{t(`scheduleKinds.${k}`)}</option>)}
              </select>
            </div>
            {schedule.kind === "Minutes" ? (
              <div className="space-y-1">
                <label htmlFor={`${id}-every`} className="block font-semibold">{t("every")}</label>
                <input id={`${id}-every`} type="number" min={5} max={1440} value={schedule.every} onChange={(e) => setSchedule({ ...schedule, every: e.target.value })} className={inputClass} />
              </div>
            ) : null}
            {schedule.kind === "Daily" || schedule.kind === "Weekly" || schedule.kind === "Monthly" ? (
              <div className="space-y-1">
                <label htmlFor={`${id}-time`} className="block font-semibold">{t("time")}</label>
                <input id={`${id}-time`} type="time" value={schedule.time} onChange={(e) => setSchedule({ ...schedule, time: e.target.value })} className={inputClass} />
              </div>
            ) : null}
            {schedule.kind === "Weekly" || schedule.kind === "Monthly" ? (
              <div className="space-y-1">
                <label htmlFor={`${id}-day`} className="block font-semibold">{schedule.kind === "Weekly" ? t("weekday") : t("monthDay")}</label>
                {schedule.kind === "Weekly" ? (
                  <select id={`${id}-day`} value={schedule.day} onChange={(e) => setSchedule({ ...schedule, day: e.target.value })} className={inputClass}>
                    {[1, 2, 3, 4, 5, 6, 7].map((d) => <option key={d} value={d}>{t(`weekdays.${d}`)}</option>)}
                  </select>
                ) : (
                  <input id={`${id}-day`} type="number" min={1} max={28} value={schedule.day} onChange={(e) => setSchedule({ ...schedule, day: e.target.value })} className={inputClass} />
                )}
              </div>
            ) : null}
          </div>
          {schedule.kind !== "None" ? (
            <div className="space-y-1">
              <label htmlFor={`${id}-schedule-input`} className="block font-semibold">{t("scheduleInput")}</label>
              <textarea id={`${id}-schedule-input`} rows={3} dir="ltr" lang="en" spellCheck={false} value={schedule.input} onChange={(e) => setSchedule({ ...schedule, input: e.target.value })} className={monoClass} />
            </div>
          ) : null}
          <button type="submit" className={secondaryButton} disabled={scheduleSaver.busy}>{t("saveSchedule")}</button>
          <SaveStatusLine status={scheduleSaver.status} />
        </form>
      </section>

      <section aria-labelledby={`${id}-secrets`} className="space-y-3">
        <h3 id={`${id}-secrets`} className="text-xl font-semibold">{t("secrets")}</h3>
        <p className="text-sm">{t("secretsIntro")}</p>
        {script.secrets.length === 0 ? <p className="text-sm">{t("noSecrets")}</p> : (
          <ul className="space-y-1">
            {script.secrets.map((s) => (
              <li key={s.name} className="flex flex-wrap items-center gap-2">
                <span dir="ltr" lang="en" className="font-mono">{s.name}</span>
                <span className="text-sm">{t("setAt", { at: date(s.updatedAt) })}</span>
                <button type="button" className={smallButton} onClick={() => removeSecret(s.name)}>{t("removeSecret", { name: s.name })}</button>
              </li>
            ))}
          </ul>
        )}
        <form onSubmit={saveSecret} className="grid max-w-2xl gap-2 sm:grid-cols-2" autoComplete="off">
          <div className="space-y-1">
            <label htmlFor={`${id}-secret-name`} className="block font-semibold">{t("secretName")}</label>
            <input id={`${id}-secret-name`} dir="ltr" lang="en" value={secret.name} maxLength={64} onChange={(e) => setSecret({ ...secret, name: e.target.value.trim() })} className={inputClass} />
          </div>
          <div className="space-y-1">
            <label htmlFor={`${id}-secret-value`} className="block font-semibold">{t("secretValue")}</label>
            <input id={`${id}-secret-value`} type="password" dir="ltr" autoComplete="new-password" value={secret.value} maxLength={8192} onChange={(e) => setSecret({ ...secret, value: e.target.value })} className={inputClass} />
          </div>
          <div className="sm:col-span-2">
            <button type="submit" className={secondaryButton} disabled={secretSaver.busy}>{t("setSecret")}</button>
            <SaveStatusLine status={secretSaver.status} />
          </div>
        </form>
      </section>

      <section aria-labelledby={`${id}-runs`} className="space-y-3">
        <h3 id={`${id}-runs`} className="text-xl font-semibold">{t("runs")}</h3>
        <p className="text-sm">{t("runsIntro")}</p>
        <button type="button" className={secondaryButton} onClick={loadRuns}>{runs ? t("refreshRuns") : t("showRuns")}</button>
        {runs ? (
          runs.length === 0 ? <p>{t("noRuns")}</p> : (
            <div className="overflow-x-auto rounded-card border border-line bg-surface shadow-card">
              <table className={tableClass}>
                <caption className="sr-only">{t("runs")}</caption>
                <thead>
                  <tr>
                    <th scope="col" className={cellClass}>{t("when")}</th>
                    <th scope="col" className={cellClass}>{t("trigger")}</th>
                    <th scope="col" className={cellClass}>{t("state")}</th>
                    <th scope="col" className={cellClass}><span className="sr-only">{t("show")}</span></th>
                  </tr>
                </thead>
                <tbody>
                  {runs.map((r) => (
                    <tr key={r.id}>
                      <td className={cellClass}>{date(r.createdAt)}</td>
                      <td className={cellClass}>{t(`triggers.${r.trigger}`)}{r.versionNumber ? ` · v${r.versionNumber}` : ""}</td>
                      <td className={cellClass}>{t(`runStatus.${r.status}`)}{r.code ? <> — <span dir="ltr" lang="en">{r.code}</span></> : null}</td>
                      <td className={cellClass}><button type="button" className={smallButton} onClick={() => showRun(r.id)}>{t("showRun", { when: date(r.createdAt) })}</button></td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )
        ) : null}
        {shownRun ? <RunView run={shownRun} display={display} /> : null}
      </section>
    </div>
  );
}
