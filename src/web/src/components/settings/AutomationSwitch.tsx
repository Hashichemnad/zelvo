"use client";

import { useState } from "react";
import { useTranslations } from "next-intl";
import { Badge, Button, SectionCard, useConfirm } from "@/components/ui";
import { putJson } from "@/lib/client-api";
import type { RunbookSettings } from "@/lib/runbooks";

/**
 * The kill switch of automatic runs (module 29, task R2; runbooks.manage): takes effect at once,
 * apart from the form's Save.
 */
export function AutomationSwitch({ initial, csrfToken }: { initial: boolean; csrfToken: string }) {
  const t = useTranslations("settings.automation");
  const confirm = useConfirm();
  const [paused, setPaused] = useState(initial);
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);

  async function change() {
    if (!paused && !(await confirm({ title: t("pauseTitle"), description: t("pauseHelp"), confirmLabel: t("pauseAll") }))) return;
    setBusy(true);
    setFailed(false);
    try {
      setPaused((await putJson<RunbookSettings>("/v1/settings/runbooks/pause", { paused: !paused }, csrfToken)).pauseAll);
    } catch {
      setFailed(true);
    } finally {
      setBusy(false);
    }
  }

  return (
    <SectionCard id="automation-switch" title={t("switchTitle")}>
      <div className="max-w-2xl space-y-3" data-testid="automation-switch">
        <p role="status"><Badge tone={paused ? "warn" : "ok"} dot>{t(paused ? "paused" : "running")}</Badge></p>
        <p className="text-sm">{t("pauseHelp")}</p>
        <Button variant={paused ? "primary" : "danger"} disabled={busy} onClick={() => void change()}>{t(paused ? "resumeAll" : "pauseAll")}</Button>
        {failed && <p role="alert" className="text-bad">{t("failed")}</p>}
      </div>
    </SectionCard>
  );
}
