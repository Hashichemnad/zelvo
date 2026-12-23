"use client";

import { useState } from "react";
import { useTranslations } from "next-intl";
import { MonitorUp } from "lucide-react";
import { useRouter } from "@/i18n/navigation";
import { Button } from "@/components/ui/Button";
import { ApiError, postJson } from "@/lib/client-api";

/**
 * Task S1: an agent asks the requester for a screen recording. Zelvo adds a public reply in the
 * requester's language with a link that opens "Record my screen" on their incident; the recording
 * comes back as an attachment once they keep it.
 */
export function AskForRecording({ incidentId, csrfToken }: { incidentId: string; csrfToken: string }) {
  const t = useTranslations("recording.ask");
  const router = useRouter();
  const [state, setState] = useState<"idle" | "sending" | "sent" | "failed" | "off">("idle");

  async function ask() {
    setState("sending");
    try {
      await postJson(`/v1/incidents/${incidentId}/recording-requests`, {}, csrfToken);
      setState("sent");
      router.refresh();
    } catch (error) {
      setState(error instanceof ApiError && error.code === "recording-off" ? "off" : "failed");
    }
  }

  return (
    <div className="flex flex-wrap items-center gap-2" data-testid="ask-recording">
      <Button type="button" variant="secondary" size="sm" onClick={() => void ask()} disabled={state === "sending"}>
        <MonitorUp aria-hidden="true" className="size-4" />
        {state === "sending" ? t("sending") : t("button")}
      </Button>
      <p role="status" className={`text-sm ${state === "failed" || state === "off" ? "text-bad" : "text-ink-muted"}`}>
        {state === "sent" ? t("sent") : state === "failed" ? t("failed") : state === "off" ? t("off") : ""}
      </p>
    </div>
  );
}
