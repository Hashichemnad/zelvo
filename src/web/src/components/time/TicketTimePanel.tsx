"use client";

import { useState } from "react";
import { useTranslations } from "next-intl";
import { useRouter } from "@/i18n/navigation";
import { postJson } from "@/lib/client-api";
import { formatDuration, type TicketTime, type TimeDisplay, type WorkType } from "@/lib/time";
import { TimeForm } from "./TimeForm";
import { TimeList } from "./TimeList";

/** A ticket's Time tab (task T3): what was logged on it and its tasks, the totals, and logging one's own. */
export function TicketTimePanel({ ticketId, time, workTypes, today, display, csrfToken }: {
  ticketId: string;
  time: TicketTime;
  workTypes: WorkType[];
  today: string;
  display: TimeDisplay;
  csrfToken: string;
}) {
  const t = useTranslations("time");
  const router = useRouter();
  const [logged, setLogged] = useState(false);
  const length = (minutes: number) => formatDuration(minutes, t, display.locale, display.digits);
  return (
    <section aria-labelledby={`time-${ticketId}`} className="space-y-4" data-testid="ticket-time">
      <div className="space-y-1">
        <h2 id={`time-${ticketId}`} className="text-lg font-semibold">{t("title")}</h2>
        <p data-testid="time-total">{t("totals", { total: length(time.total.minutes), billable: length(time.total.billableMinutes), other: length(time.total.nonBillableMinutes) })}</p>
        <p className="text-sm text-ink-muted">{t("staffOnly")}</p>
      </div>
      <TimeList entries={time.items} tasks={time.tasks} workTypes={workTypes} today={today} display={display} csrfToken={csrfToken} caption={t("title")} />
      <div className="space-y-3 rounded-card border border-line bg-surface-muted p-(--space-card)">
        <h3 className="font-semibold">{t("form.add")}</h3>
        <TimeForm kind="add" workTypes={workTypes} tasks={time.tasks} today={today}
          onSave={async (values) => {
            setLogged(false);
            await postJson("/v1/time-entries", { ticketId, ...values }, csrfToken);
            setLogged(true);
            router.refresh();
          }} />
        <p role="status" aria-live="polite" className="text-ok">{logged ? t("logged") : ""}</p>
      </div>
    </section>
  );
}
