"use client";

import { useId, useState } from "react";
import { useTranslations } from "next-intl";
import { ProblemsSummary, problemsFrom, type Problem } from "@/components/ui/ProblemsSummary";
import { SaveBar } from "@/components/ui/SaveBar";
import { ApiError, putJson } from "@/lib/client-api";
import type { AttachmentSettings } from "@/lib/incidents";

/** Settings → Attachments: largest file and accepted file types (decision 2026-11-22); whether files are scanned. */
export function AttachmentSettingsForm({ initial, csrfToken }: { initial: AttachmentSettings; csrfToken: string }) {
  const t = useTranslations("settings.attachments");
  const tCommon = useTranslations("common");
  const id = useId();
  const [maxSizeMb, setMaxSizeMb] = useState(initial.maxSizeMb);
  const [allowed, setAllowed] = useState(new Set(initial.allowedExtensions));
  const [status, setStatus] = useState<"idle" | "saving" | "saved" | "failed" | "rateLimited">("idle");
  const [problems, setProblems] = useState<Problem[]>([]);
  const [saved, setSaved] = useState({ maxSizeMb: initial.maxSizeMb, allowed: [...initial.allowedExtensions].sort().join(",") });
  const dirty = maxSizeMb !== saved.maxSizeMb || [...allowed].sort().join(",") !== saved.allowed;

  async function save(event: React.FormEvent) {
    event.preventDefault();
    setStatus("saving");
    setProblems([]);
    try {
      const saved = await putJson<AttachmentSettings>(
        "/v1/settings/attachments",
        { maxSizeMb, allowedExtensions: initial.availableExtensions.filter((e) => allowed.has(e)) },
        csrfToken,
      );
      setAllowed(new Set(saved.allowedExtensions));
      setSaved({ maxSizeMb: saved.maxSizeMb, allowed: [...saved.allowedExtensions].sort().join(",") });
      setStatus("saved");
    } catch (error) {
      setStatus(error instanceof ApiError && error.rateLimited ? "rateLimited" : "failed");
      setProblems(problemsFrom(error).map((p) => (p.key.toLowerCase().includes("size") ? { ...p, key: t("maxSize"), href: `#${id}-size` } : p)));
    }
  }

  return (
    <form onSubmit={save} className="max-w-2xl space-y-5" data-testid="attachment-settings">
      <ProblemsSummary problems={problems} />
      <p className={initial.scanningEnabled ? "" : "font-semibold text-warn"}>{initial.scanningEnabled ? t("scanningOn") : t("scanningOff")}</p>
      <div className="space-y-1">
        <label htmlFor={`${id}-size`} className="block font-semibold">
          {t("maxSize")}
        </label>
        <input id={`${id}-size`} type="number" min={1} max={100} value={maxSizeMb} onChange={(e) => setMaxSizeMb(Number(e.target.value))}
          aria-describedby={`${id}-size-hint`} className="w-32 rounded-control border border-line bg-surface px-3 py-2 text-ink focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand" />
        <p id={`${id}-size-hint`} className="text-sm text-ink-muted">{t("maxSizeHint")}</p>
      </div>
      <fieldset className="space-y-2">
        <legend className="font-semibold">{t("types")}</legend>
        <div className="grid grid-cols-2 gap-2 sm:grid-cols-4">
          {initial.availableExtensions.map((extension) => (
            <label key={extension} className="flex items-center gap-2" dir="ltr">
              <input
                type="checkbox"
                checked={allowed.has(extension)}
                onChange={(e) => {
                  const next = new Set(allowed);
                  if (e.target.checked) next.add(extension);
                  else next.delete(extension);
                  setAllowed(next);
                }}
              />
              .{extension}
            </label>
          ))}
        </div>
      </fieldset>
      <SaveBar
        dirty={dirty}
        busy={status === "saving"}
        saveLabel={t("save")}
        busyLabel={t("saving")}
        statusTone={status === "saved" ? "ok" : status === "failed" || status === "rateLimited" ? "bad" : "muted"}
        status={status === "saved" ? t("saved") : status === "failed" ? t("failed") : status === "rateLimited" ? tCommon("rateLimited") : null}
        onDiscard={() => { setMaxSizeMb(saved.maxSizeMb); setAllowed(new Set(saved.allowed ? saved.allowed.split(",") : [])); setStatus("idle"); }}
      />
    </form>
  );
}
