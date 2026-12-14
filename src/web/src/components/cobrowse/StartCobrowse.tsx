"use client";

import { useState } from "react";
import { useTranslations } from "next-intl";
import { ScreenShare } from "lucide-react";
import { useRouter } from "@/i18n/navigation";
import { Button } from "@/components/ui/Button";
import { ApiError, postJson } from "@/lib/client-api";
import type { CobrowseSession } from "@/lib/cobrowse";

/**
 * Task S2: an agent asks the requester of a ticket, or a signed-in visitor of a chat, to share their
 * portal tab. The requester accepts in the portal; the agent's viewer opens at once and waits.
 */
export function StartCobrowse({ ticketId, chatSessionId, csrfToken }: { ticketId?: string; chatSessionId?: string; csrfToken: string }) {
  const t = useTranslations("cobrowse.start");
  const router = useRouter();
  const [state, setState] = useState<"idle" | "sending" | "failed">("idle");
  const [problem, setProblem] = useState<string | null>(null);

  async function start() {
    setState("sending");
    setProblem(null);
    try {
      const session = await postJson<CobrowseSession>("/v1/cobrowse/sessions", ticketId ? { ticketId } : { chatSessionId }, csrfToken);
      router.push(`/cobrowse/${session.id}`);
    } catch (error) {
      setState("failed");
      const code = error instanceof ApiError ? error.code : null;
      setProblem(code && ["cobrowse-off", "cobrowse-busy", "own-ticket", "visitor-not-signed-in"].includes(code) ? t(`problems.${code}`) : t("failed"));
    }
  }

  return (
    <div className="flex flex-wrap items-center gap-2" data-testid="start-cobrowse">
      <Button type="button" variant="secondary" size="sm" onClick={() => void start()} disabled={state === "sending"}>
        <ScreenShare aria-hidden="true" className="size-4" />
        {state === "sending" ? t("sending") : t("button")}
      </Button>
      <p role="status" className="text-sm text-bad">{problem ?? ""}</p>
    </div>
  );
}
