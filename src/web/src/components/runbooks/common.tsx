"use client";

import { useTranslations } from "next-intl";
import { Badge } from "@/components/ui/Badge";
import { riskTones, runTones, type Risk, type RunStatus } from "@/lib/runbooks";

/** A run's status in words. */
export function RunStatusBadge({ status, dryRun = false }: { status: RunStatus; dryRun?: boolean }) {
  const t = useTranslations("runbooks");
  return (
    <span className="inline-flex flex-wrap items-center gap-1">
      <Badge tone={runTones[status]} dot>{t(`runStatus.${status}`)}</Badge>
      {dryRun && <Badge>{t("dryRun")}</Badge>}
    </span>
  );
}

/** A runbook's risk level in words. */
export function RiskBadge({ risk }: { risk: Risk | null }) {
  const t = useTranslations("runbooks");
  return risk ? <Badge tone={riskTones[risk]}>{t(`risk.${risk}`)}</Badge> : <Badge>{t("notApproved")}</Badge>;
}

/** An error code of the runbook endpoints in the person's language, else a general message. */
export function useRunbookError() {
  const t = useTranslations("runbooks");
  return (code: string | null | undefined) => (code && t.has(`errors.${code}`) ? t(`errors.${code}`) : t("errors.general"));
}
