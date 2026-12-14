"use client";

import { useId, useState, type FormEvent } from "react";
import { useTranslations } from "next-intl";
import { putJson } from "@/lib/client-api";
import { recordingLengths, type RecordingSettings } from "@/lib/recording";
import { inputClass } from "./integrations/ui";
import { SaveBar } from "@/components/ui/SaveBar";

/**
 * Settings → Recording and co-browse (module 31, task S1): whether requesters may record their
 * screen, the longest recording and whether the microphone may be used.
 */
export function RecordingSettingsForm({ initial, csrfToken, fileTypesAllowed }: {
  initial: RecordingSettings;
  csrfToken: string;
  /** Whether the tenant's attachment allowlist has WebM or MP4 (Settings → Attachments). */
  fileTypesAllowed: boolean;
}) {
  const t = useTranslations("settings.recording");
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
      const next = await putJson<RecordingSettings>("/v1/settings/recording", value, csrfToken);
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
    <form onSubmit={submit} className="max-w-2xl space-y-4" noValidate data-testid="recording-settings">
      <fieldset className="space-y-3">
        <legend className="text-lg font-semibold">{t("recordingTitle")}</legend>
        <label className="flex items-start gap-2">
          <input type="checkbox" checked={value.recordingEnabled} className="mt-1" aria-describedby={`${id}-enabled-help`}
            onChange={(e) => setValue({ ...value, recordingEnabled: e.target.checked })} />
          <span>
            <span className="font-semibold">{t("enabled")}</span>
            <span id={`${id}-enabled-help`} className="block text-sm text-ink-muted">{t("enabledHelp")}</span>
          </span>
        </label>
        {!fileTypesAllowed && <p role="note" className="text-sm text-bad" data-testid="recording-types-missing">{t("typesMissing")}</p>}
        <div className="space-y-1">
          <label htmlFor={`${id}-length`} className="font-semibold">{t("maxLength")}</label>
          <select id={`${id}-length`} className={inputClass} value={value.maxSeconds} aria-describedby={`${id}-length-help`}
            onChange={(e) => setValue({ ...value, maxSeconds: Number(e.target.value) })}>
            {(recordingLengths as readonly number[]).includes(value.maxSeconds) ? null : <option value={value.maxSeconds}>{t("seconds", { n: value.maxSeconds })}</option>}
            {recordingLengths.map((seconds) => (
              <option key={seconds} value={seconds}>{seconds < 60 ? t("seconds", { n: seconds }) : t("minutes", { n: seconds / 60 })}</option>
            ))}
          </select>
          <p id={`${id}-length-help`} className="text-sm text-ink-muted">{t("maxLengthHelp")}</p>
        </div>
        <label className="flex items-start gap-2">
          <input type="checkbox" checked={value.microphone} className="mt-1" aria-describedby={`${id}-mic-help`}
            onChange={(e) => setValue({ ...value, microphone: e.target.checked })} />
          <span>
            <span className="font-semibold">{t("microphone")}</span>
            <span id={`${id}-mic-help`} className="block text-sm text-ink-muted">{t("microphoneHelp")}</span>
          </span>
        </label>
      </fieldset>
      {/* Task S2: co-browse of the portal. */}
      <fieldset className="space-y-3">
        <legend className="text-lg font-semibold">{t("cobrowseLegend")}</legend>
        <label className="flex items-start gap-2">
          <input type="checkbox" checked={value.cobrowseEnabled} className="mt-1" aria-describedby={`${id}-cobrowse-help`} data-testid="cobrowse-enabled"
            onChange={(e) => setValue({ ...value, cobrowseEnabled: e.target.checked })} />
          <span>
            <span className="font-semibold">{t("cobrowseEnabled")}</span>
            <span id={`${id}-cobrowse-help`} className="block text-sm text-ink-muted">{t("cobrowseHelp")}</span>
          </span>
        </label>
      </fieldset>
      <SaveBar dirty={dirty} busy={busy} saveLabel={t("save")} onDiscard={() => { setValue(saved); setMessage(null); }}
        status={message?.text ?? null} statusTone={message?.ok ? "ok" : "bad"} />
    </form>
  );
}
