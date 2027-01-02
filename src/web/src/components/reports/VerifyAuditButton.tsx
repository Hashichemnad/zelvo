"use client";

import { useState } from "react";
import { useTranslations } from "next-intl";
import { ShieldCheck } from "lucide-react";
import { buttonClass } from "@/components/ui/Button.classes";
import { useRouter } from "@/i18n/navigation";
import { getJson } from "@/lib/client-api";

/** "Verify the audit log" (gap G-07, task Q2): checks the hash chain, then shows the page with the outcome. */
export function VerifyAuditButton() {
  const t = useTranslations("reports.evidence");
  const router = useRouter();
  const [state, setState] = useState<"idle" | "busy" | "failed">("idle");

  async function verify() {
    setState("busy");
    try {
      await getJson("/v1/audit/verification");
      setState("idle");
      router.refresh();
    } catch {
      setState("failed");
    }
  }

  return (
    <span className="inline-flex flex-wrap items-center gap-2">
      <button type="button" onClick={() => void verify()} disabled={state === "busy"} className={buttonClass("secondary", "sm")} data-testid="verify-audit">
        <ShieldCheck aria-hidden="true" className="size-4" />
        {t(state === "busy" ? "verifying" : "verify")}
      </button>
      <span aria-live="polite" className="text-sm text-bad">{state === "failed" ? t("verifyFailed") : ""}</span>
    </span>
  );
}
