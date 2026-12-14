"use client";

import { useState } from "react";
import { useTranslations } from "next-intl";
import { LifeBuoy } from "lucide-react";
import { Button } from "@/components/ui/Button";
import { ApiError, postJson } from "@/lib/client-api";
import type { CobrowseCode } from "@/lib/cobrowse";
import type { DigitSystem } from "@/lib/format";

/** The code in the person's digits (Arabic-Indic when chosen). */
function inDigits(code: string, digits: DigitSystem): string {
  return digits === "arab" ? code.replace(/\d/g, (d) => String.fromCharCode(0x0660 + Number(d))) : code;
}

/**
 * Task S2, "Get help": the requester makes a six-digit code to read out to the service desk
 * (10 minutes; Zelvo keeps only its hash). When the agent types it, this tab asks once more
 * before anything is shared.
 */
export function GetHelpCode({ csrfToken, digits }: { csrfToken: string; digits: DigitSystem }) {
  const t = useTranslations("cobrowse.getHelp");
  const [code, setCode] = useState<CobrowseCode | null>(null);
  const [busy, setBusy] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);

  async function make() {
    setBusy(true);
    setProblem(null);
    try {
      setCode(await postJson<CobrowseCode>("/v1/me/cobrowse/code", {}, csrfToken));
    } catch (error) {
      const known = error instanceof ApiError && (error.code === "cobrowse-off" || error.code === "cobrowse-busy");
      setProblem(known ? t(`problems.${(error as ApiError).code}`) : t("failed"));
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="space-y-4">
      <Button onClick={() => void make()} disabled={busy} data-testid="get-help-code-make">
        <LifeBuoy aria-hidden="true" className="size-4" />
        {code ? t("again") : t("make")}
      </Button>
      <p role="status" aria-live="polite" className="text-sm text-bad">{problem ?? ""}</p>
      {code && (
        <div className="rounded-card border border-line bg-brand-soft p-(--space-card)" data-testid="get-help-code">
          <p className="font-semibold">{t("yourCode")}</p>
          {/* Read out digit by digit; the spaced copy is for screen readers. */}
          <p className="my-2 font-mono text-4xl font-bold tracking-[0.3em]" dir="ltr" aria-hidden="true" data-testid="get-help-code-value">
            {inDigits(code.code, digits)}
          </p>
          <p className="sr-only">{code.code.split("").join(" ")}</p>
          <p className="text-sm text-ink-muted">{t("validFor")}</p>
        </div>
      )}
    </div>
  );
}
