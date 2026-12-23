"use client";

import { Play, Square, Timer as TimerIcon } from "lucide-react";
import { useEffect, useState } from "react";
import { useTranslations } from "next-intl";
import { Link, useRouter } from "@/i18n/navigation";
import { ApiError, deleteRequest, postJson } from "@/lib/client-api";
import { textOf } from "@/lib/directory";
import { formatElapsed, ticketHref, type RunningTimer, type TimeDisplay, type WorkType } from "@/lib/time";
import { Button } from "@/components/ui/Button";
import { Dialog } from "@/components/ui/Dialog";
import { useConfirm } from "@/components/ui/useConfirm";
import { TimeForm } from "./TimeForm";

/**
 * The person's timer (task T3). It is kept on the server, so it goes on when the page is closed
 * and on another device; one runs per person. On a ticket it starts and stops there; when it runs
 * on another ticket the person is shown which.
 */
export function Timer({ ticketId, timer, workTypes, today, display, csrfToken }: {
  /** The ticket shown, or null on the Time page. */
  ticketId: string | null;
  timer: RunningTimer | null;
  workTypes: WorkType[];
  today: string;
  display: TimeDisplay;
  csrfToken: string;
}) {
  const t = useTranslations("time");
  const router = useRouter();
  const confirm = useConfirm();
  // Null until the browser shows the page: the server's clock is not the person's.
  const [now, setNow] = useState<number | null>(null);
  const [stopping, setStopping] = useState<number | null>(null);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ ok: boolean; text: string } | null>(null);
  const startedAt = timer?.startedAt ?? null;
  useEffect(() => {
    if (!startedAt) return;
    const tick = () => setNow(Date.now());
    const first = window.setTimeout(tick, 0);
    const every = window.setInterval(tick, 1000);
    return () => {
      window.clearTimeout(first);
      window.clearInterval(every);
    };
  }, [startedAt]);

  async function run(action: () => Promise<unknown>, done: string) {
    setBusy(true);
    setMessage(null);
    try {
      await action();
      setMessage({ ok: true, text: done });
      router.refresh();
    } catch (error) {
      const code = error instanceof ApiError ? error.code : null;
      setMessage({ ok: false, text: code && t.has(`errors.${code}` as never) ? t(`errors.${code}` as never) : t("errors.failed") });
      if (code === "timer-running" || code === "timer-not-running") router.refresh();
    } finally {
      setBusy(false);
    }
  }
  async function discard() {
    if (await confirm({ title: t("timer.discardTitle"), description: t("timer.discardHelp"), confirmLabel: t("timer.discard") })) {
      await run(() => deleteRequest("/v1/me/timer", csrfToken), t("timer.discarded"));
    }
  }

  const here = timer !== null && (ticketId === null || timer.ticket.id === ticketId);
  if (ticketId === null && !timer && !message) return null;
  return (
    <section aria-label={t("timer.title")} className="flex flex-wrap items-center gap-3 rounded-card border border-line bg-surface px-(--space-card) py-3 text-ink shadow-card" data-testid="timer">
      <TimerIcon aria-hidden="true" className={`size-5 shrink-0 ${here ? "text-brand" : "text-ink-muted"}`} />
      {timer ? (
        <p className="min-w-0">
          {here && ticketId !== null ? t("timer.running") : (
            <>
              {t("timer.runningOn")}{" "}
              <Link href={ticketHref(timer.ticket)} className="inline-block min-h-[24px] font-semibold text-brand underline-offset-4 hover:underline"><span dir="ltr">{timer.ticket.number}</span></Link>
              {timer.ticket.title && <bdi className="ms-1.5">{timer.ticket.title}</bdi>}
            </>
          )}
          {timer.task && <span className="text-ink-muted" dir="auto"> · {textOf(timer.task.name, display.locale as "en" | "ar")}</span>}
        </p>
      ) : <p className="text-ink-muted">{t("timer.idle")}</p>}
      {timer && now !== null && (
        <span role="timer" className="font-mono text-lg font-semibold tabular-nums" dir="ltr" data-volatile="">
          {formatElapsed((now - Date.parse(timer.startedAt)) / 1000, display.locale, display.digits)}
        </span>
      )}
      <div className="ms-auto flex flex-wrap items-center gap-2">
        {!timer && ticketId !== null && (
          <Button variant="secondary" size="sm" disabled={busy} data-testid="timer-start"
            onClick={() => void run(() => postJson("/v1/me/timer", { ticketId }, csrfToken), t("timer.started"))}>
            <Play aria-hidden="true" className="size-4 rtl:rotate-180" />{t("timer.start")}
          </Button>
        )}
        {here && (
          <>
            <Button size="sm" disabled={busy} data-testid="timer-stop" onClick={() => setStopping(Math.min(1440, Math.max(1, Math.ceil((Date.now() - Date.parse(timer.startedAt)) / 60_000))))}>
              <Square aria-hidden="true" className="size-4" />{t("timer.stop")}
            </Button>
            <Button variant="ghost" size="sm" disabled={busy} onClick={() => void discard()}>{t("timer.discard")}</Button>
          </>
        )}
      </div>
      <p role="status" aria-live="polite" className={message ? `basis-full text-sm ${message.ok ? "text-ok" : "text-bad"}` : "sr-only"}>{message?.text}</p>
      {timer && stopping !== null && (
        <Dialog open onOpenChange={(open) => { if (!open) setStopping(null); }} title={t("timer.stopTitle")} description={t("timer.stopHelp")}>
          <TimeForm kind="stop" workTypes={workTypes} tasks={[]} today={today} ranMinutes={stopping} onCancel={() => setStopping(null)}
            onSave={async (values) => {
              await postJson("/v1/me/timer/stop", values, csrfToken);
              setStopping(null);
              setMessage({ ok: true, text: t("logged") });
              router.refresh();
            }} />
        </Dialog>
      )}
    </section>
  );
}
