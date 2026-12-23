"use client";

import { useCallback, useEffect, useId, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { Localized } from "@/components/directory/common";
import { fieldInput } from "@/components/forms/ui";
import { Badge, Button, buttonClass } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import type { Locale } from "@/i18n/routing";
import { ApiError, getJson, postJson } from "@/lib/client-api";
import { formatDateTime, type DateDisplayOptions } from "@/lib/format";
import { typedInput, type Paged, type Run, type RunbookChoice, type RunbookSuggestion, type RunSummary, type RunTarget } from "@/lib/runbooks";
import { RiskBadge, RunStatusBadge, useRunbookError } from "./common";
import { RunView } from "./RunView";

/**
 * Runbooks on a record (module 29, task R1; runbooks.run): the approved runbooks that may act for
 * the incident, alert group or configuration item, the one form that starts them with their inputs
 * filled in, and the runs so far with the open one step by step.
 */
export function RunbookPanel({ target, csrfToken, display, canStart = true, headingLevel = 2 }: {
  target: RunTarget;
  csrfToken: string;
  display: DateDisplayOptions;
  /** False on closed incidents: runs are still shown. */
  canStart?: boolean;
  headingLevel?: 2 | 3;
}) {
  const t = useTranslations("runbooks");
  const locale = useLocale() as Locale;
  const id = useId();
  const errorOf = useRunbookError();
  const [choices, setChoices] = useState<RunbookChoice[] | null>(null);
  const [runs, setRuns] = useState<RunSummary[]>([]);
  const [failed, setFailed] = useState(false);
  const [chosen, setChosen] = useState("");
  const [item, setItem] = useState("");
  const [values, setValues] = useState<Record<string, string>>({});
  const [changeNumber, setChangeNumber] = useState("");
  const [needsChange, setNeedsChange] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [open, setOpen] = useState<Run | null>(null);
  const [suggestions, setSuggestions] = useState<RunbookSuggestion[]>([]);
  const query = new URLSearchParams(target as Record<string, string>).toString();
  const Heading = headingLevel === 2 ? "h2" : "h3";

  const suggestable = !!(target.ticketId ?? target.alertGroupId);

  const load = useCallback(async () => {
    const [c, r, s] = await Promise.all([
      canStart ? getJson<RunbookChoice[]>(`/v1/runbook-choices?${query}`) : Promise.resolve([]),
      getJson<Paged<RunSummary>>(`/v1/runbook-runs?${query}&dryRun=false&pageSize=20`),
      // Task R2: what the AI suggests here; nobody misses it when it cannot be read.
      canStart && suggestable ? getJson<RunbookSuggestion[]>(`/v1/runbook-suggestions?${query}`).catch(() => []) : Promise.resolve([]),
    ]);
    return { c, r: r.items, s };
  }, [query, canStart, suggestable]);

  useEffect(() => {
    let live = true;
    load().then(async ({ c, r, s }) => {
      if (!live) return;
      setChoices(c);
      setRuns(r);
      setSuggestions(s);
      // A run that is going on is shown at once.
      const going = r.find((x) => !x.finishedAt);
      if (going) {
        const run = await getJson<Run>(`/v1/runbook-runs/${going.id}`);
        if (live) setOpen(run);
      }
    }).catch(() => live && setFailed(true));
    return () => {
      live = false;
    };
  }, [load]);

  const choice = choices?.find((c) => c.id === chosen) ?? null;
  function choose(runbookId: string) {
    const next = choices?.find((c) => c.id === runbookId);
    setChosen(runbookId);
    setError(null);
    setNeedsChange(false);
    setItem(next?.configurationItemId ?? (next?.configurationItems.length === 1 ? next.configurationItems[0]!.id : ""));
    setValues(Object.fromEntries((next?.inputs ?? []).map((i) => {
      const value = next?.values[i.key];
      return [i.key, value === undefined || value === null ? "" : typeof value === "string" ? value : JSON.stringify(value)];
    })));
  }

  async function start() {
    if (!choice) return;
    setBusy(true);
    setError(null);
    try {
      let changeId: string | undefined;
      if (needsChange && changeNumber.trim()) {
        const found = await getJson<Paged<{ id: string; number: string }>>(`/v1/changes?${new URLSearchParams({ number: changeNumber.trim(), pageSize: "5" })}`);
        changeId = found.items.find((c) => c.number.toLowerCase() === changeNumber.trim().toLowerCase())?.id;
        if (!changeId) {
          setError(errorOf("change-not-found"));
          return;
        }
      }
      const inputs = Object.fromEntries(choice.inputs.map((i) => [i.key, typedInput(i.type, values[i.key] ?? "")]).filter(([, v]) => v !== undefined));
      const run = await postJson<Run>(`/v1/runbooks/${choice.id}/run`, { ...target, configurationItemId: item || target.configurationItemId, inputs, changeId, askApproval: choice.risk === "High" || undefined }, csrfToken);
      setOpen(run);
      setRuns((current) => [run.run, ...current]);
      choose("");
    } catch (e) {
      const code = e instanceof ApiError ? e.code : null;
      setNeedsChange((current) => current || code === "blackout");
      setError(errorOf(code));
    } finally {
      setBusy(false);
    }
  }

  async function answer(suggestion: RunbookSuggestion, use: boolean) {
    setBusy(true);
    setError(null);
    try {
      if (use) {
        const run = await postJson<Run>(`/v1/runbook-suggestions/${suggestion.id}/run`, {}, csrfToken);
        setOpen(run);
        setRuns((current) => [run.run, ...current]);
      } else {
        await postJson(`/v1/runbook-suggestions/${suggestion.id}/dismiss`, {}, csrfToken);
      }
      setSuggestions((current) => current.filter((s) => s.id !== suggestion.id));
    } catch (e) {
      setError(errorOf(e instanceof ApiError ? e.code : null));
    } finally {
      setBusy(false);
    }
  }

  async function show(runId: string) {
    setError(null);
    try {
      setOpen(await getJson<Run>(`/v1/runbook-runs/${runId}`));
    } catch {
      setError(errorOf(null));
    }
  }

  if (failed) return <p role="alert">{t("unavailable")}</p>;
  if (!choices) return <p role="status">{t("loading")}</p>;
  return (
    <div className="space-y-(--space-gap)" data-testid="runbook-panel">
      {suggestions.map((s) => (
        <section key={s.id} aria-labelledby={`${id}-s-${s.id}`} className="max-w-3xl space-y-2 rounded-card border border-line bg-brand-soft p-(--space-card)" data-testid="runbook-suggestion">
          <Heading id={`${id}-s-${s.id}`} className="font-semibold">{t("suggestion.title")} <Link href={`/runbooks/${s.runbook.id}`} className="text-brand underline"><Localized text={s.runbook.name} locale={locale} /></Link></Heading>
          <p className="flex flex-wrap items-center gap-2"><RiskBadge risk={s.risk} />{s.changesSystems && <Badge tone="warn">{t("changesSystems")}</Badge>}<span className="text-sm">{t("suggestion.confidence", { percent: s.confidence })}</span></p>
          {s.reason && <p dir="auto">{s.reason}</p>}
          {s.inputs.some((i) => s.values[i.key] !== undefined) && (
            <dl className="grid gap-x-4 gap-y-1 text-sm sm:grid-cols-[max-content_1fr]">
              {s.inputs.filter((i) => s.values[i.key] !== undefined).map((i) => (
                <div key={i.key} className="contents"><dt className="font-semibold"><Localized text={{ en: i.label.en ?? null, ar: i.label.ar ?? null }} locale={locale} /></dt><dd><bdi>{String(s.values[i.key])}</bdi></dd></div>
              ))}
            </dl>
          )}
          <p className="text-sm">{t("suggestion.help")}</p>
          <div className="flex flex-wrap gap-2">
            <Button size="sm" disabled={busy} onClick={() => void answer(s, true)}>{t(s.risk === "High" ? "askApproval" : "run")}</Button>
            <Button size="sm" variant="secondary" disabled={busy} onClick={() => void answer(s, false)}>{t("suggestion.dismiss")}</Button>
          </div>
        </section>
      ))}
      {canStart && (choices.length === 0 ? <p className="text-ink-muted">{t("noneApply")}</p> : (
        <section aria-labelledby={`${id}-start`} className="space-y-3">
          <Heading id={`${id}-start`} className="text-lg font-semibold">{t("runOne")}</Heading>
          <label className="block max-w-xl space-y-1">
            <span className="block font-semibold">{t("runbook")}</span>
            <select className={fieldInput} value={chosen} onChange={(e) => choose(e.target.value)} data-testid="runbook-choice">
              <option value="">{t("choose")}</option>
              {choices.map((c) => <option key={c.id} value={c.id}>{c.number} · {c.name[locale] ?? c.name.en ?? c.name.ar}</option>)}
            </select>
          </label>
          {choice && (
            <div className="max-w-xl space-y-3">
              <p><Localized text={choice.description} locale={locale} /></p>
              <p className="flex flex-wrap items-center gap-2">
                <RiskBadge risk={choice.risk} />
                {choice.changesSystems && <Badge tone="warn">{t("changesSystems")}</Badge>}
                <span className="text-sm text-ink-muted">{t("stepCount", { count: choice.steps })}</span>
                <Link href={`/runbooks/${choice.id}`} className="text-sm text-brand underline">{t("seeSteps")}</Link>
              </p>
              {choice.configurationItems.length > 0 && !target.configurationItemId && (
                <label className="block space-y-1">
                  <span className="block font-semibold">{t("item")}</span>
                  <select className={fieldInput} value={item} required={choice.needsItem} onChange={(e) => setItem(e.target.value)}>
                    <option value="">{choice.needsItem ? t("choose") : t("noItem")}</option>
                    {choice.configurationItems.map((i) => <option key={i.id} value={i.id}>{i.number} {i.name}</option>)}
                  </select>
                </label>
              )}
              {choice.inputs.map((input) => (
                <label key={input.key} className={input.type === "Boolean" ? "flex items-center gap-2" : "block space-y-1"}>
                  {input.type === "Boolean" && (
                    <input type="checkbox" className="size-5" checked={values[input.key] === "true"} onChange={(e) => setValues({ ...values, [input.key]: String(e.target.checked) })} />
                  )}
                  <span className="font-semibold">
                    <Localized text={{ en: input.label.en ?? null, ar: input.label.ar ?? null }} locale={locale} />{input.required && <> <span className="font-normal">{t("required")}</span></>}
                  </span>
                  {input.type !== "Boolean" && (
                    <input className={fieldInput} dir="auto" value={values[input.key] ?? ""} maxLength={2000} required={input.required}
                      inputMode={input.type === "Number" ? "decimal" : undefined} onChange={(e) => setValues({ ...values, [input.key]: e.target.value })} />
                  )}
                </label>
              ))}
              {needsChange && (
                <label className="block space-y-1">
                  <span className="block font-semibold">{t("emergencyChange")}</span>
                  <input className={fieldInput} dir="ltr" value={changeNumber} placeholder="CHG-000000" onChange={(e) => setChangeNumber(e.target.value)} />
                </label>
              )}
              {choice.risk === "High" && <p className="text-sm">{t("highRisk")}</p>}
              <Button onClick={() => void start()} disabled={busy || (choice.needsItem && !item && !target.configurationItemId)} data-testid="runbook-start">{t(choice.risk === "High" ? "askApproval" : "run")}</Button>
            </div>
          )}
          {error && <p role="alert" className="text-bad">{error}</p>}
        </section>
      ))}
      {open && (
        <section aria-labelledby={`${id}-open`} className="space-y-3 rounded-card border border-line p-(--space-card)">
          <Heading id={`${id}-open`} className="text-lg font-semibold">
            <Localized text={open.run.runbook.name} locale={locale} /> <Link href={`/runbooks/runs/${open.run.id}`} className="text-brand underline"><bdi dir="ltr" className="whitespace-nowrap">{open.run.number}</bdi></Link>
          </Heading>
          <RunView key={open.run.id} initial={open} csrfToken={csrfToken} display={display} headingLevel={3} />
        </section>
      )}
      <section aria-labelledby={`${id}-runs`} className="space-y-2">
        <Heading id={`${id}-runs`} className="text-lg font-semibold">{t("runsHere")}</Heading>
        {runs.length === 0 ? <p className="text-ink-muted">{t("noRuns")}</p> : (
          <ul className="divide-y divide-line">
            {runs.map((r) => (
              <li key={r.id} className="flex flex-wrap items-center gap-2 py-2">
                <bdi dir="ltr" className="whitespace-nowrap font-mono text-sm">{r.number}</bdi>
                <Localized text={r.runbook.name} locale={locale} />
                {open?.run.id !== r.id && <RunStatusBadge status={r.status} />}
                <span className="text-sm text-ink-muted">{formatDateTime(new Date(r.createdAt), display)}</span>
                {open?.run.id !== r.id && (
                  <button type="button" className={buttonClass("secondary", "sm")} onClick={() => void show(r.id)}>{t("showRun")}<span className="sr-only"> <bdi dir="ltr">{r.number}</bdi></span></button>
                )}
              </li>
            ))}
          </ul>
        )}
      </section>
    </div>
  );
}
