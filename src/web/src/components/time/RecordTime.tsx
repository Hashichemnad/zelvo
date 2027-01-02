import "server-only";
import type { ReactNode } from "react";
import { getTranslations } from "next-intl/server";
import { Badge, type RecordTab } from "@/components/ui";
import { getCurrentUser, getJsonAs } from "@/lib/api";
import { formatDuration, todayIn, type RunningTimer, type TicketTime, type TimeDisplay, type TimeSettings } from "@/lib/time";
import { TicketTimePanel } from "./TicketTimePanel";
import { Timer } from "./Timer";

/** What a staff record page shows of working time: a chip with the total, the timer above the tabs, and the Time tab. */
export interface RecordTime {
  chip: ReactNode;
  timer: ReactNode;
  tabs: RecordTab[];
}

const nothing: RecordTime = { chip: null, timer: null, tabs: [] };

/**
 * Working time of a ticket of any record type (module 30, task T3), for people who may log time in
 * an organisation that serves clients; nothing for everyone else, and when the API does not answer.
 */
export async function loadRecordTime({ ticketId, permissions, token, tenant, csrfToken, display }: {
  ticketId: string;
  permissions: readonly string[];
  token: string;
  tenant: string;
  csrfToken: string;
  display: TimeDisplay;
}): Promise<RecordTime> {
  // One call per request, shared with the shell.
  if (!permissions.includes("time.log") || !(await getCurrentUser(token, tenant))?.clients) return nothing;
  const [t, time, settings, timer] = await Promise.all([
    getTranslations({ locale: display.locale, namespace: "time" }),
    getJsonAs<TicketTime>(`/api/v1/tickets/${ticketId}/time`, token, tenant),
    getJsonAs<TimeSettings>("/api/v1/settings/time", token, tenant),
    // 204 without a timer: no body, so null.
    getJsonAs<RunningTimer>("/api/v1/me/timer", token, tenant),
  ]);
  if (!time || !settings) return nothing;
  const today = todayIn(display.timeZone);
  const shared = { workTypes: settings.workTypes, today, display, csrfToken };
  return {
    chip: time.total.minutes > 0
      ? <Badge><span data-testid="time-chip">{t("chip", { duration: formatDuration(time.total.minutes, t, display.locale, display.digits) })}</span></Badge>
      : null,
    timer: <Timer key={`timer-${ticketId}`} ticketId={ticketId} timer={timer} {...shared} />,
    tabs: [{ key: "time", label: t("tab"), count: time.items.length, content: <TicketTimePanel key={`time-${ticketId}`} ticketId={ticketId} time={time} {...shared} /> }],
  };
}
