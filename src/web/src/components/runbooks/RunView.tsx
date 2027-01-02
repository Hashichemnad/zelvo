"use client";

import { useCallback, useEffect, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { Localized } from "@/components/directory/common";
import { codeClass } from "@/components/settings/integrations/ui";
import { Badge, Button, useConfirm } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import type { Locale } from "@/i18n/routing";
import { ApiError, getJson, postJson } from "@/lib/client-api";
import { formatDateTime, type DateDisplayOptions } from "@/lib/format";
import { useLive } from "@/lib/live";
import { isOver, stepTones, type Run, type RunStep } from "@/lib/runbooks";
import { RiskBadge, RunStatusBadge, useRunbookError } from "./common";

const link = "text-brand underline";

/**
 * One run of a runbook (module 29, task R1), step by step as it happens: followed over the live
 * channel (`runbookChanged`), else read again every five seconds until it ends. Outputs are
 * masked by the API. Answers the step that waits for a person, and stops the run.
 */
export function RunView({ initial, csrfToken, display, headingLevel = 2 }: { initial: Run; csrfToken: string; display: DateDisplayOptions; headingLevel?: 2 | 3 }) {
  const t = useTranslations("runbooks");
  const locale = useLocale() as Locale;
  const confirm = useConfirm();
  const errorOf = useRunbookError();
  const [value, setValue] = useState(initial);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const run = value.run;
  const over = isOver(run.status);
  const Heading = headingLevel === 2 ? "h2" : "h3";

  const reload = useCallback(async () => {
    try {
      setValue(await getJson<Run>(`/v1/runbook-runs/${run.id}`));
    } catch {
      // The next message or look tries again.
    }
  }, [run.id]);
  const live = useLive(over ? null : csrfToken, {
    runbookChanged: (message) => {
      if ((message as { runId?: string } | undefined)?.runId === run.id) void reload();
    },
  });
  useEffect(() => {
    if (over) return;
    // Live updates come at once; this catches what a lost connection missed.
    const timer = setInterval(() => void reload(), live === "live" ? 15000 : 5000);
    return () => clearInterval(timer);
  }, [over, live, reload]);

  async function act(path: string, body?: unknown) {
    setBusy(true);
    setError(null);
    try {
      setValue(await postJson<Run>(`/v1/runbook-runs/${run.id}/${path}`, body, csrfToken));
    } catch (e) {
      setError(errorOf(e instanceof ApiError ? e.code : null));
      void reload();
    } finally {
      setBusy(false);
    }
  }

  const waiting = value.steps.find((s) => s.status === "WaitingForPerson");
  const inputs = value.inputs.filter((i) => value.input[i.key] !== undefined && value.input[i.key] !== null);
  const step = (s: RunStep) => (
    <li key={s.id} className="space-y-1 border-s-2 border-line ps-3" data-testid={`run-step-${s.phase === "Rollback" ? "undo-" : ""}${s.key}`}>
      <p className="flex flex-wrap items-center gap-2">
        <Badge tone={stepTones[s.status]}>{t(`stepStatus.${s.status}`)}</Badge>
        <span className="font-semibold"><Localized text={s.name} locale={locale} /></span>
        {s.type && <span className="text-sm text-ink-muted">{t(`stepTypes.${s.type}`)}</span>}
        {s.externalReference && <span className="text-sm text-ink-muted">{t("job")} <bdi dir="ltr" className="font-mono">{s.externalReference}</bdi></span>}
      </p>
      {s.decidedBy && <p className="text-sm">{t(s.status === "Failed" ? "refusedBy" : "confirmedBy", { who: s.decidedBy.displayName ?? t("someone") })}</p>}
      {s.error && <p className={`text-sm ${s.status === "Failed" ? "text-bad" : "text-ink-muted"}`}>{t.has(`stepCodes.${s.code}`) ? t(`stepCodes.${s.code}`) : null}{" "}<bdi dir="ltr" lang="en">{s.error}</bdi></p>}
      {(s.request || Object.keys(s.output).length > 0) && (
        <details className="text-sm" open={s.status === "Failed" || (run.dryRun && !!s.request)}>
          <summary className="cursor-pointer font-semibold">{t("requestAndOutput")}</summary>
          {s.request && (
            <div className="mt-1">
              <p className="text-ink-muted">{t(run.dryRun ? "wouldSend" : "sent")}</p>
              <code className={codeClass} dir="ltr">{s.request}</code>
            </div>
          )}
          {Object.keys(s.output).length > 0 && (
            <dl className="mt-1 space-y-1">
              {Object.entries(s.output).map(([key, text]) => (
                <div key={key}>
                  <dt className="text-ink-muted" dir="ltr">{key}</dt>
                  <dd><code className={codeClass} dir="auto">{text ?? "—"}</code></dd>
                </div>
              ))}
            </dl>
          )}
        </details>
      )}
    </li>
  );
  const forward = value.steps.filter((s) => s.phase === "Forward");
  const undo = value.steps.filter((s) => s.phase === "Rollback");

  return (
    <div className="space-y-(--space-gap)" data-testid="runbook-run">
      <div className="space-y-1">
        <div className="flex flex-wrap items-center gap-2">
          <span role="status" aria-live="polite"><RunStatusBadge status={run.status} dryRun={run.dryRun} /></span>
          <RiskBadge risk={run.risk} />
          {value.stopRequestedBy && !over && <span className="text-sm">{t("stopping")}</span>}
        </div>
        <p className="text-sm text-ink-muted">
          {run.requestedBy || run.trigger === "Manual" || run.trigger === "DryRun"
            ? t("startedBy", { who: run.requestedBy?.displayName ?? t("someone"), at: formatDateTime(new Date(run.createdAt), display) })
            : <>{t("startedAutomatically", { by: t(`triggers.${run.trigger}`), at: formatDateTime(new Date(run.createdAt), display) })}{run.rule && <> · <Localized text={run.rule.name} locale={locale} /></>}</>}
          {run.verifyUntil && <> · {t("verifyUntil", { at: formatDateTime(new Date(run.verifyUntil), display) })}</>}
          {run.finishedAt && <> · {t("endedAt", { at: formatDateTime(new Date(run.finishedAt), display) })}</>}
        </p>
        <p className="flex flex-wrap gap-x-4 gap-y-1 text-sm">
          {run.ticket && <span>{t("ticket")} <Link href={`/incidents/${run.ticket.id}`} className={link}><bdi dir="ltr" className="whitespace-nowrap">{run.ticket.number}</bdi></Link></span>}
          {run.alertGroup && <span>{t("alertGroup")} <Link href={`/events?group=${run.alertGroup.id}`} className={link}><bdi>{run.alertGroup.title}</bdi></Link></span>}
          {run.configurationItem && <span>{t("item")} <Link href={`/cmdb/${run.configurationItem.id}`} className={link}><bdi dir="ltr" className="whitespace-nowrap">{run.configurationItem.number}</bdi> <bdi>{run.configurationItem.name}</bdi></Link></span>}
          {run.change && <span>{t("change")} <Link href={`/changes/${run.change.id}`} className={link}><bdi dir="ltr" className="whitespace-nowrap">{run.change.number}</bdi></Link></span>}
        </p>
        {inputs.length > 0 && (
          <p className="text-sm">{inputs.map((i) => (
            <span key={i.key} className="me-4"><Localized text={{ en: i.label.en ?? null, ar: i.label.ar ?? null }} locale={locale} />: <bdi>{typeof value.input[i.key] === "string" ? (value.input[i.key] as string) : JSON.stringify(value.input[i.key])}</bdi></span>
          ))}</p>
        )}
      </div>
      {waiting && value.canConfirm && (
        <div className="space-y-2 rounded-card border-2 border-warn bg-surface p-(--space-card)" role="group" aria-label={t("confirmTitle")} data-testid="runbook-confirm">
          <p className="font-semibold">{t("confirmTitle")}</p>
          <p dir="auto">{waiting.request ?? waiting.message?.[locale]}</p>
          <div className="flex flex-wrap gap-2">
            <Button onClick={() => void act("confirm", { confirmed: true })} disabled={busy}>{t("goOn")}</Button>
            <Button variant="secondary" disabled={busy} onClick={async () => {
              if (await confirm({ title: t("refuse"), description: t("refuseHelp") })) await act("confirm", { confirmed: false });
            }}>{t("refuse")}</Button>
          </div>
        </div>
      )}
      <Heading className="text-lg font-semibold">{t("steps")}</Heading>
      <ol className="space-y-4">{forward.map(step)}</ol>
      {undo.length > 0 && (
        <>
          <Heading className="text-lg font-semibold">{t("undoSteps")}</Heading>
          {run.dryRun && <p className="text-sm text-ink-muted">{t("undoDryRun")}</p>}
          <ol className="space-y-4">{undo.map(step)}</ol>
        </>
      )}
      {value.canStop && !over && (
        <Button variant="danger" disabled={busy} onClick={async () => {
          if (await confirm({ title: t("stop"), description: t("stopHelp") })) await act("stop");
        }}>{t("stop")}</Button>
      )}
      {error && <p role="alert" className="text-bad">{error}</p>}
    </div>
  );
}
