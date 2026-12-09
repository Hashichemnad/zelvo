"use client";

import { useEffect, useState } from "react";
import { useTranslations } from "next-intl";
import { ApiError, postJson } from "@/lib/client-api";
import { buttonClass } from "@/components/ui/Button.classes";
import { SectionCard } from "@/components/ui";

/** Where the link's token waits while the person signs in (the sign-in redirects drop the fragment). */
export const verifyTokenKey = "zelvo.assistant-verify";

type Outcome = "idle" | "working" | "proven" | "not-valid" | "other-person" | "no-link" | "failed";

/**
 * Task M4 (decision 22): proves the person's identity for the virtual agent's sensitive action. The
 * token comes from the address's fragment (never sent to the server in the address), is kept in
 * this tab's session storage while the person signs in, and is sent once to the API.
 */
export function VerifyIdentity({ signedIn, csrfToken, signInHref }: { signedIn: boolean; csrfToken: string; signInHref: string }) {
  const t = useTranslations("channels.verify");
  const [outcome, setOutcome] = useState<Outcome>("idle");

  useEffect(() => {
    let active = true;
    const run = async () => {
      // Read the link once the page is in the browser; the outcome is set after a tick, never during render.
      await Promise.resolve();
      const fromHash = window.location.hash.startsWith("#") ? window.location.hash.slice(1) : "";
      if (fromHash) {
        window.sessionStorage.setItem(verifyTokenKey, fromHash);
        // The secret leaves the address bar and the history entry.
        window.history.replaceState(null, "", window.location.pathname + window.location.search);
      }
      const token = window.sessionStorage.getItem(verifyTokenKey);
      if (!token) {
        if (active) setOutcome("no-link");
        return;
      }
      if (!signedIn || !active) return;
      window.sessionStorage.removeItem(verifyTokenKey);
      setOutcome("working");
      try {
        await postJson("/v1/assistant/verify", { token }, csrfToken);
        setOutcome("proven");
      } catch (refused: unknown) {
        const code = refused instanceof ApiError ? refused.code : null;
        setOutcome(code === "link-other-person" ? "other-person" : code === "link-not-valid" ? "not-valid" : "failed");
      }
    };
    void run();
    return () => {
      active = false;
    };
  }, [signedIn, csrfToken]);

  if (outcome === "idle" && !signedIn) {
    return (
      <SectionCard title={t("signInTitle")}>
        <p>{t("signInText")}</p>
        <a href={signInHref} className={buttonClass("primary")} data-testid="verify-sign-in">{t("signIn")}</a>
      </SectionCard>
    );
  }

  const messages: Record<Exclude<Outcome, "idle">, string> = {
    working: t("working"),
    proven: t("proven"),
    "not-valid": t("notValid"),
    "other-person": t("otherPerson"),
    "no-link": t("noLink"),
    failed: t("failed"),
  };
  const text = outcome === "idle" ? t("working") : messages[outcome];
  return (
    <SectionCard title={t("resultTitle")}>
      <p role={outcome === "proven" || outcome === "working" ? "status" : "alert"} data-testid="verify-outcome" data-outcome={outcome}>
        {text}
      </p>
    </SectionCard>
  );
}
