"use client";

import { useId, useState, type FormEvent } from "react";
import { useTranslations } from "next-intl";
import { fieldInput } from "@/components/forms/ui";
import { SaveBar } from "@/components/ui/SaveBar";
import { putJson } from "@/lib/client-api";
import type { RunbookSettings } from "@/lib/runbooks";

/** Settings → Automation (module 29, task R1): whether authors may approve their own runbooks, and the limits of automatic runs (task R2). */
export function AutomationSettingsForm({ initial, canChange, csrfToken }: { initial: RunbookSettings; canChange: boolean; csrfToken: string }) {
  const t = useTranslations("settings.automation");
  const id = useId();
  const [saved, setSaved] = useState(initial);
  const [value, setValue] = useState(initial);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ ok: boolean; text: string } | null>(null);
  const dirty = JSON.stringify(value) !== JSON.stringify(saved);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    try {
      const next = await putJson<RunbookSettings>("/v1/settings/runbooks", { selfApproval: value.selfApproval, runsPerHour: value.runsPerHour, aiMayStartLowRisk: value.aiMayStartLowRisk }, csrfToken);
      setSaved(next);
      setValue(next);
      setMessage({ ok: true, text: t("saved") });
    } catch {
      setMessage({ ok: false, text: t("failed") });
    } finally {
      setBusy(false);
    }
  }

  return (
    <form onSubmit={submit} className="max-w-2xl space-y-4" noValidate data-testid="automation-settings">
      <fieldset className="space-y-3" disabled={!canChange}>
        <legend className="text-lg font-semibold">{t("approvalTitle")}</legend>
        <label className="flex items-start gap-2">
          <input type="checkbox" checked={value.selfApproval} className="mt-0.5 size-5" aria-describedby={`${id}-self-help`} onChange={(e) => setValue({ ...value, selfApproval: e.target.checked })} />
          <span>
            <span className="font-semibold">{t("selfApproval")}</span>
            <span id={`${id}-self-help`} className="block text-sm text-ink-muted">{t("selfApprovalHelp")}</span>
          </span>
        </label>
      </fieldset>
      <fieldset className="space-y-3" disabled={!canChange}>
        <legend className="text-lg font-semibold">{t("limitsTitle")}</legend>
        <label className="block space-y-1">
          <span className="block font-semibold">{t("runsPerHour")}</span>
          <input type="number" min={1} max={1000} className={`${fieldInput} max-w-32`} value={Number.isNaN(value.runsPerHour) ? "" : value.runsPerHour} aria-describedby={`${id}-hour-help`}
            onChange={(e) => setValue({ ...value, runsPerHour: e.target.valueAsNumber })} />
          <span id={`${id}-hour-help`} className="block text-sm text-ink-muted">{t("runsPerHourHelp")}</span>
        </label>
        <label className="flex items-start gap-2">
          <input type="checkbox" checked={value.aiMayStartLowRisk} className="mt-0.5 size-5" aria-describedby={`${id}-ai-help`} onChange={(e) => setValue({ ...value, aiMayStartLowRisk: e.target.checked })} />
          <span>
            <span className="font-semibold">{t("aiMayStart")}</span>
            <span id={`${id}-ai-help`} className="block text-sm text-ink-muted">{t("aiMayStartHelp")}</span>
          </span>
        </label>
      </fieldset>
      {canChange && <SaveBar dirty={dirty} busy={busy} saveLabel={t("save")} onDiscard={() => { setValue(saved); setMessage(null); }} status={message?.text ?? null} statusTone={message?.ok ? "ok" : "bad"} />}
    </form>
  );
}
