"use client";

import { useState, type FormEvent } from "react";
import { useTranslations } from "next-intl";
import { useRouter } from "@/i18n/navigation";
import { Button } from "@/components/ui/Button";
import { controlClass } from "@/components/ui/Button.classes";
import { ApiError, postJson } from "@/lib/client-api";
import type { CobrowseSession } from "@/lib/cobrowse";

/**
 * Task S2: the agent types the six-digit code a requester reads out from "Get help". The requester
 * still accepts in the portal before anything is shared; five wrong codes in ten minutes wait.
 */
export function JoinWithCode({ csrfToken }: { csrfToken: string }) {
  const t = useTranslations("cobrowse.join");
  const router = useRouter();
  const [code, setCode] = useState("");
  const [busy, setBusy] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);

  async function submit(event: FormEvent) {
    event.preventDefault();
    const digits = code.replace(/[٠-٩]/g, (d) => String(d.charCodeAt(0) - 0x0660)).replace(/\D/g, "");
    if (digits.length !== 6) {
      setProblem(t("sixDigits"));
      return;
    }
    setBusy(true);
    setProblem(null);
    try {
      const session = await postJson<CobrowseSession>("/v1/cobrowse/sessions", { code: digits }, csrfToken);
      router.push(`/cobrowse/${session.id}`);
    } catch (error) {
      const known = error instanceof ApiError && error.code && ["cobrowse-code-unknown", "cobrowse-code-tries", "cobrowse-off", "own-ticket"].includes(error.code);
      setProblem(known ? t(`problems.${(error as ApiError).code}`) : t("failed"));
      setBusy(false);
    }
  }

  return (
    <form onSubmit={(e) => void submit(e)} className="flex flex-wrap items-end gap-3" noValidate>
      <div className="space-y-1">
        <label htmlFor="cobrowse-code" className="block font-semibold">{t("label")}</label>
        <p id="cobrowse-code-hint" className="text-sm text-ink-muted">{t("hint")}</p>
        <input
          id="cobrowse-code"
          inputMode="numeric"
          autoComplete="off"
          maxLength={7}
          dir="ltr"
          className={`${controlClass} w-40 font-mono tracking-widest`}
          value={code}
          onChange={(e) => setCode(e.target.value)}
          aria-describedby={`cobrowse-code-hint${problem ? " cobrowse-code-problem" : ""}`}
          aria-invalid={problem ? true : undefined}
          data-testid="cobrowse-code"
        />
      </div>
      <Button type="submit" disabled={busy} data-testid="cobrowse-join">{t("join")}</Button>
      <p id="cobrowse-code-problem" role="status" className="w-full text-sm text-bad">{problem ?? ""}</p>
    </form>
  );
}
