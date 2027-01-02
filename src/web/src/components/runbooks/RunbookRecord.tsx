"use client";

import { useId, useState, type FormEvent, type ReactNode } from "react";
import { useLocale, useTranslations } from "next-intl";
import { BilingualInputs, Localized, SaveStatusLine, dangerButton, primaryButton, secondaryButton, useSaver } from "@/components/directory/common";
import { fieldInput } from "@/components/forms/ui";
import { codeClass } from "@/components/settings/integrations/ui";
import { Badge, Fact, RecordHeader, RecordTabs, type RecordTab } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import type { Locale } from "@/i18n/routing";
import { ApiError, getJson, patchJson, postJson } from "@/lib/client-api";
import { formatDateTime, type DateDisplayOptions } from "@/lib/format";
import { dryRunDefaults, risks, typedInputs, type Names, type Risk, type Run, type Runbook, type RunbookParts, type RunbookStep, type RunbookVersion } from "@/lib/runbooks";
import { RiskBadge, RunStatusBadge, useRunbookError } from "./common";
import type { TriggerChoices } from "./AutomaticEditor";
import { RunbookEditor } from "./RunbookEditor";
import { RunbookInputFields } from "./RunbookInputs";
import { RunView } from "./RunView";

const text = (n: Names | null | undefined) => ({ en: n?.en ?? null, ar: n?.ar ?? null });

/** The steps of a version in words: what each does, what it is given, and what undoes it. */
export function StepList({ version }: { version: RunbookVersion }) {
  const t = useTranslations("runbooks");
  const locale = useLocale() as Locale;
  const target = (key: string) => version.stepTargets.find((s) => s.key === key)?.name;
  const body = (s: RunbookStep, targetName: string | undefined): ReactNode => (
    <>
      <p className="flex flex-wrap items-center gap-2">
        <span className="font-semibold"><Localized text={text(s.name)} locale={locale} /></span>
        <Badge>{t(`stepTypes.${s.type}`)}</Badge>
        {targetName && <bdi className="text-sm text-ink-muted">{targetName}</bdi>}
      </p>
      {s.type === "Wait" && <p className="text-sm">{t("waits", { seconds: s.waitSeconds ?? 0 })}</p>}
      {s.type === "Confirm" && <p className="text-sm"><Localized text={text(s.message)} locale={locale} /></p>}
      {s.check && <p className="text-sm">{t("checks", { attempts: s.check.attempts })} <bdi dir="ltr" className="font-mono">{s.check.condition.source}</bdi> {t(`editor.operators.${s.check.condition.operator}`)} <bdi>{s.check.condition.value}</bdi></p>}
      {Object.keys(s.inputs ?? {}).length > 0 && <code className={codeClass} dir="ltr">{Object.entries(s.inputs ?? {}).map(([k, v]) => `${k}: ${v}`).join("\n")}</code>}
    </>
  );
  if (version.steps.length === 0) return <p className="text-ink-muted">{t("editor.noSteps")}</p>;
  return (
    <ol className="space-y-4" data-testid="runbook-steps">
      {version.steps.map((s) => (
        <li key={s.key} className="space-y-1 border-s-2 border-line ps-3">
          {body(s, target(s.key))}
          {s.rollback && <div className="ms-4 space-y-1 border-s-2 border-line ps-3"><p className="text-sm font-semibold">{t("undoneBy")}</p>{body(s.rollback, undefined)}</div>}
        </li>
      ))}
    </ol>
  );
}

/**
 * One runbook on the record page pattern (module 29, task R1): Details, Steps (with the editor
 * for runbooks.manage), Versions (dry run and approval with a risk level by someone else), Runs
 * and History.
 */
export function RunbookRecord({ initial, parts, classes, groups, triggerChoices, canManage, canApprove, csrfToken, display, runs, runCount, history }: {
  initial: Runbook;
  /** What steps can use; null for people who may not write runbooks. */
  parts: RunbookParts | null;
  classes: { id: string; name: Names }[];
  groups: { id: string; name: Names }[];
  triggerChoices?: TriggerChoices;
  canManage: boolean;
  canApprove: boolean;
  csrfToken: string;
  display: DateDisplayOptions;
  runs: ReactNode;
  runCount: number;
  history: ReactNode;
}) {
  const t = useTranslations("runbooks");
  const tUi = useTranslations("ui.record");
  const locale = useLocale() as Locale;
  const id = useId();
  const errorOf = useRunbookError();
  const [runbook, setRunbook] = useState(initial);
  const [details, setDetails] = useState({ name: { en: initial.name.en ?? "", ar: initial.name.ar ?? "" }, description: { en: initial.description.en ?? "", ar: initial.description.ar ?? "" } });
  const [risk, setRisk] = useState<Risk>(initial.draft?.proposedRisk ?? "Medium");
  const [dryRun, setDryRun] = useState<Run | null>(null);
  const [dryRunValues, setDryRunValues] = useState(() => dryRunDefaults(initial.draft?.inputs ?? []));
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const saver = useSaver();
  const shown = runbook.current ?? runbook.draft;
  const when = (value: string | null) => (value ? formatDateTime(new Date(value), display) : "—");

  async function patch(body: unknown) {
    const saved = await saver.run(() => patchJson<Runbook>(`/v1/runbooks/${runbook.id}`, body, csrfToken, { "If-Match": runbook.etag }));
    if (saved) setRunbook(saved);
  }

  async function act(action: () => Promise<void>) {
    setBusy(true);
    setError(null);
    try {
      await action();
    } catch (e) {
      setError(errorOf(e instanceof ApiError ? e.code : null));
    } finally {
      setBusy(false);
    }
  }

  const startDryRun = () => act(async () => {
    setDryRun(null);
    setDryRun(await postJson<Run>(`/v1/runbooks/${runbook.id}/dry-run`, { versionId: runbook.draft?.id, inputs: typedInputs(runbook.draft?.inputs ?? [], dryRunValues) }, csrfToken));
  });
  const approve = () => act(async () => {
    // The dry run just watched may have ended since the page was read.
    setRunbook(await postJson<Runbook>(`/v1/runbooks/${runbook.id}/draft/approve`, { risk, contentHash: runbook.draft?.contentHash }, csrfToken));
    setDryRun(null);
  });
  const refresh = () => act(async () => setRunbook(await getJson<Runbook>(`/v1/runbooks/${runbook.id}`)));

  const targets = (v: RunbookVersion) => v.classes.length + v.configurationItems.length === 0 ? t("anyItem") : (
    <>{v.classes.map((c, i) => <span key={c.id}>{i > 0 && ", "}<Localized text={c.name} locale={locale} /></span>)}
      {v.classes.length > 0 && v.configurationItems.length > 0 && ", "}
      {v.configurationItems.map((c, i) => <span key={c.id}>{i > 0 && ", "}<Link href={`/cmdb/${c.id}`} className="text-brand underline"><bdi>{c.name}</bdi></Link></span>)}</>
  );

  const tabs: RecordTab[] = [
    {
      key: "details", label: tUi("details"),
      content: (
        <>
          <p className="max-w-3xl"><Localized text={runbook.description} locale={locale} /></p>
          <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            <Fact label={t("editor.key")}><bdi dir="ltr">{runbook.key}</bdi></Fact>
            <Fact label={t("lastRun")}>{when(runbook.lastRunAt)}</Fact>
            {shown && <Fact label={t("actsOn")}>{targets(shown)}</Fact>}
            {shown && <Fact label={t("actsForGroups")}>{shown.groups.length === 0 ? t("everyGroup") : shown.groups.map((g, i) => <span key={g.id}>{i > 0 && ", "}<Localized text={g.name} locale={locale} /></span>)}</Fact>}
            {shown?.changeTemplate && <Fact label={t("editor.changeTemplate")}><Localized text={shown.changeTemplate.name} locale={locale} /></Fact>}
            {runbook.current && <Fact label={t("approvedBy")}><bdi>{runbook.current.approvedBy?.displayName ?? "—"}</bdi>, {when(runbook.current.approvedAt)}</Fact>}
          </dl>
          <section aria-labelledby={`${id}-automatic`} className="max-w-3xl space-y-2" data-testid="runbook-automatic-state">
            <h2 id={`${id}-automatic`} className="text-lg font-semibold">{t("automatic.title")}</h2>
            <p>{runbook.current?.automatic?.triggers.length
              ? t(runbook.current.automatic.startItself ? "automatic.startsItself" : "automatic.offeredOnly", { count: runbook.current.automatic.triggers.length })
              : t("automatic.never")}</p>
            {runbook.automaticPausedAt && (
              <p role="status"><Badge tone="warn" dot>{t("automatic.paused")}</Badge> {runbook.automaticPausedBy
                ? t("automatic.pausedBy", { who: runbook.automaticPausedBy.displayName ?? t("someone"), at: when(runbook.automaticPausedAt) })
                : t("automatic.pausedAfterFailures", { at: when(runbook.automaticPausedAt) })}</p>
            )}
            {canManage && runbook.current && (
              <button type="button" className={secondaryButton} disabled={busy} onClick={() => void act(async () =>
                setRunbook(await postJson<Runbook>(`/v1/runbooks/${runbook.id}/automatic/${runbook.automaticPausedAt ? "resume" : "pause"}`, {}, csrfToken)))}>
                {t(runbook.automaticPausedAt ? "automatic.resume" : "automatic.pause")}
              </button>
            )}
          </section>
          {canManage && (
            <form className="max-w-2xl space-y-3" onSubmit={(e: FormEvent) => {
              e.preventDefault();
              void patch({ name: { en: details.name.en.trim() || null, ar: details.name.ar.trim() || null }, description: { en: details.description.en.trim() || null, ar: details.description.ar.trim() || null } });
            }}>
              <h2 className="text-lg font-semibold">{t("editDetails")}</h2>
              <BilingualInputs id={`${id}-name`} label={t("name")} en={details.name.en} ar={details.name.ar} maxLength={150} onChange={(name) => setDetails({ ...details, name })} />
              <BilingualInputs id={`${id}-description`} label={t("description")} en={details.description.en} ar={details.description.ar} maxLength={2000} onChange={(description) => setDetails({ ...details, description })} />
              <div className="flex flex-wrap gap-2">
                <button type="submit" className={secondaryButton} disabled={saver.busy}>{t("saveDetails")}</button>
                <button type="button" className={runbook.active ? dangerButton : secondaryButton} disabled={saver.busy} onClick={() => void patch({ active: !runbook.active })}>{t(runbook.active ? "switchOff" : "switchOn")}</button>
              </div>
              <SaveStatusLine status={saver.status} />
            </form>
          )}
        </>
      ),
    },
    {
      key: "steps", label: t("steps"), count: shown?.steps.length,
      content: canManage && parts
        ? <RunbookEditor runbook={runbook} parts={parts} classes={classes} groups={groups} triggerChoices={triggerChoices} csrfToken={csrfToken} onSaved={(next) => {
            setRunbook(next);
            setDryRun(null);
            setDryRunValues(dryRunDefaults(next.draft?.inputs ?? []));
            if (next.draft) setRisk(next.draft.proposedRisk);
          }} />
        : shown ? <StepList version={shown} /> : <p>{t("editor.noSteps")}</p>,
    },
    {
      key: "versions", label: t("versions"), count: runbook.versions.length,
      content: (
        <>
          {runbook.draft && (
            <section aria-labelledby={`${id}-draft`} className="space-y-3 rounded-card border border-line p-(--space-card)" data-testid="runbook-draft">
              <h2 id={`${id}-draft`} className="text-lg font-semibold">{t("draftVersion", { number: runbook.draft.number })}</h2>
              <p className="text-sm">{t("draftBy", { who: runbook.draft.updatedBy?.displayName ?? t("someone"), at: when(runbook.draft.updatedAt) })}</p>
              {runbook.draft.problems.length > 0 && <p className="text-bad">{t("editor.problemsTitle", { count: runbook.draft.problems.length })}</p>}
              <StepList version={runbook.draft} />
              <p className="text-sm" data-testid="draft-dry-run">
                {runbook.draft.dryRun
                  ? <>{t("lastDryRun")} <Link href={`/runbooks/runs/${runbook.draft.dryRun.id}`} className="text-brand underline"><bdi dir="ltr">{runbook.draft.dryRun.number}</bdi></Link> <RunStatusBadge status={runbook.draft.dryRun.status} /></>
                  : t("dryRunNeeded")}
              </p>
              {canManage && (
                <form className="max-w-xl space-y-3" onSubmit={(e) => { e.preventDefault(); void startDryRun(); }}>
                  {runbook.draft.inputs.length > 0 && <p className="text-sm">{t("dryRunValues")}</p>}
                  <RunbookInputFields inputs={runbook.draft.inputs} values={dryRunValues} onChange={setDryRunValues} />
                  <button type="submit" className={secondaryButton} disabled={busy || runbook.draft.problems.length > 0}>{t("startDryRun")}</button>
                </form>
              )}
              <div className="flex flex-wrap items-end gap-3">
                {dryRun && <button type="button" className={secondaryButton} disabled={busy} onClick={() => void refresh()}>{t("refresh")}</button>}
                {canApprove && (runbook.draft.canApprove ? (
                  <>
                    <label className="block space-y-1">
                      <span className="block text-sm font-semibold">{t("riskLevel")}</span>
                      <select className={fieldInput} value={risk} onChange={(e) => setRisk(e.target.value as Risk)}>
                        {risks.map((r) => <option key={r} value={r}>{t(`risk.${r}`)}</option>)}
                      </select>
                    </label>
                    <button type="button" className={primaryButton} disabled={busy || runbook.draft.problems.length > 0} onClick={() => void approve()}>{t("approve")}</button>
                  </>
                ) : <p className="text-sm">{t("fourEyes")}</p>)}
              </div>
              {error && <p role="alert" className="text-bad">{error}</p>}
              {dryRun && <RunView key={dryRun.run.id} initial={dryRun} csrfToken={csrfToken} display={display} headingLevel={3} />}
            </section>
          )}
          <ul className="divide-y divide-line">
            {runbook.versions.filter((v) => v.state !== "Draft").map((v) => (
              <li key={v.id} className="flex flex-wrap items-center gap-2 py-2">
                <span className="font-semibold">{t("version", { number: v.number })}</span>
                <Badge tone={v.state === "Approved" ? "ok" : "neutral"}>{t(`versionState.${v.state}`)}</Badge>
                {v.risk && <RiskBadge risk={v.risk} />}
                <span className="text-sm text-ink-muted">{v.approvedAt ? t("approvedByAt", { who: v.approvedBy?.displayName ?? t("someone"), at: when(v.approvedAt) }) : when(v.createdAt)}</span>
              </li>
            ))}
          </ul>
        </>
      ),
    },
    { key: "runs", label: t("runs"), count: runCount, content: runs },
    { key: "history", label: tUi("history"), content: history },
  ];

  return (
    <article aria-labelledby="runbook-heading" className="space-y-(--space-gap)" data-layout="wide">
      <RecordHeader headingId="runbook-heading" backHref="/runbooks" backLabel={t("back")} number={runbook.number} title={<Localized text={runbook.name} locale={locale} />}
        chips={
          <>
            <Badge tone={runbook.active ? "ok" : "neutral"}>{t(runbook.active ? "on" : "off")}</Badge>
            <RiskBadge risk={runbook.current?.risk ?? null} />
            {shown?.changesSystems && <Badge tone="warn">{t("changesSystems")}</Badge>}
            {runbook.automaticPausedAt && <Badge tone="warn">{t("automatic.paused")}</Badge>}
            {runbook.draft && <Badge tone="brand">{t("draftVersion", { number: runbook.draft.number })}</Badge>}
          </>
        } />
      <RecordTabs label={tUi("tabs")} tabs={tabs} />
    </article>
  );
}
