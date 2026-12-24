import type { LocalizedText } from "./api";
import { displayLocale, type CalendarSystem, type DigitSystem } from "./format";
import { formatDay, type KeyCount, type ReportName, type SlaFigures, type SlaRow } from "./reports";

/**
 * Working time on tickets and tasks, contracted hours and the client report (module 30, task T3),
 * as the API returns them. Hours only: Zelvo keeps no prices.
 */

export interface TimeFigures {
  billableMinutes: number;
  nonBillableMinutes: number;
  minutes: number;
}

export interface TimeTicket {
  id: string;
  number: string;
  type: string;
  /** The key of a custom record type. */
  recordType: string | null;
  title: string | null;
  clientId: string | null;
}

export interface TimeTask {
  id: string;
  name: LocalizedText;
}

export interface TimeEntry {
  id: string;
  ticket: TimeTicket;
  task: TimeTask | null;
  person: { id: string; name: string };
  /** yyyy-MM-dd. */
  date: string;
  minutes: number;
  billable: boolean;
  workType: string;
  workTypeName: ReportName | null;
  note: string | null;
  canEdit: boolean;
  createdAt: string;
  updatedAt: string;
  etag: string;
}

/** GET /api/v1/tickets/{id}/time. */
export interface TicketTime {
  items: TimeEntry[];
  total: TimeFigures;
  tasks: TimeTask[];
}

/** GET /api/v1/time-entries. */
export interface TimePage {
  items: TimeEntry[];
  page: number;
  pageSize: number;
  totalCount: number;
  total: TimeFigures;
}

/** GET /api/v1/me/timer (204 when none runs). */
export interface RunningTimer {
  ticket: TimeTicket;
  task: TimeTask | null;
  startedAt: string;
}

export interface WorkType {
  key: string;
  name: ReportName;
  billable: boolean;
  active: boolean;
}

/** Settings → Time tracking. */
export interface TimeSettings {
  editDays: number;
  workTypes: WorkType[];
}

export const maxWorkTypes = 30;
export const maxEditDays = 90;
export const maxEntryMinutes = 1440;

/** GET /api/v1/clients/{id}/contracts. */
export interface ClientContract {
  /** First month, yyyy-MM. */
  month: string;
  /** Null when the contract ends with this month. */
  hoursPerMonth: number | null;
  overageNote: LocalizedText;
  updatedAt: string;
}

export interface TimeRow {
  key: string;
  name: ReportName | null;
  time: TimeFigures;
}

/** GET /api/v1/reports/billing. */
export interface BillingReport {
  from: string;
  to: string;
  clientId: string;
  clientName: ReportName;
  created: number;
  resolved: number;
  byType: KeyCount[];
  byPriority: KeyCount[];
  byChannel: KeyCount[];
  time: TimeFigures;
  timeByWorkType: TimeRow[];
  timeByGroup: TimeRow[];
  /** Null for the client's own people. */
  timeByPerson: TimeRow[] | null;
  response: SlaFigures;
  resolution: SlaFigures;
  slaByPriority: SlaRow[];
  contract: { hoursPerMonth: number; usedMinutes: number; usedPercent: number | null; overMinutes: number; overageNote: ReportName } | null;
}

/** Hours and minutes of a duration, for the `time.duration` texts. */
export function splitMinutes(minutes: number): { hours: number; minutes: number } {
  return { hours: Math.floor(minutes / 60), minutes: minutes % 60 };
}

/** "1 h 30 min" in the reader's language and digits; `t` reads the `time` texts. */
export function formatDuration(minutes: number, t: (key: "hours" | "minutes" | "hoursMinutes", values: Record<string, string>) => string, locale: string, digits: DigitSystem): string {
  const n = (v: number) => new Intl.NumberFormat(displayLocale(locale), { numberingSystem: digits }).format(v);
  const { hours, minutes: rest } = splitMinutes(minutes);
  if (hours === 0) return t("minutes", { minutes: n(rest) });
  if (rest === 0) return t("hours", { hours: n(hours) });
  return t("hoursMinutes", { hours: n(hours), minutes: n(rest) });
}

/** What has passed since a timer was started, as h:mm:ss in the reader's digits. */
export function formatElapsed(seconds: number, locale: string, digits: DigitSystem): string {
  const two = new Intl.NumberFormat(displayLocale(locale), { numberingSystem: digits, minimumIntegerDigits: 2, useGrouping: false });
  const one = new Intl.NumberFormat(displayLocale(locale), { numberingSystem: digits, useGrouping: false });
  const s = Math.max(0, Math.floor(seconds));
  return `${one.format(Math.floor(s / 3600))}:${two.format(Math.floor(s / 60) % 60)}:${two.format(s % 60)}`;
}

/** The minutes of the hours and minutes boxes, or null when they are not a duration of 1 minute to 24 hours. */
export function readDuration(hours: string, minutes: string): number | null {
  const h = hours.trim() === "" ? 0 : Number(hours);
  const m = minutes.trim() === "" ? 0 : Number(minutes);
  if (!Number.isInteger(h) || !Number.isInteger(m) || h < 0 || m < 0) return null;
  const total = h * 60 + m;
  return total >= 1 && total <= maxEntryMinutes ? total : null;
}

/** Today in the organisation's time zone, yyyy-MM-dd. */
export function todayIn(timeZone: string, now = new Date()): string {
  return new Intl.DateTimeFormat("en-CA", { timeZone, year: "numeric", month: "2-digit", day: "2-digit" }).format(now);
}

/** The months to choose a client report from, the latest first (yyyy-MM); the current one included. */
export function recentMonths(today: string, count = 24): string[] {
  const year = Number(today.slice(0, 4));
  const month = Number(today.slice(5, 7));
  return Array.from({ length: count }, (_, i) => {
    const at = year * 12 + (month - 1) - i;
    return `${Math.floor(at / 12)}-${String((at % 12) + 1).padStart(2, "0")}`;
  });
}

/** The month before the one of `today`: the last complete one. */
export function lastMonth(today: string): string {
  return recentMonths(today, 2)[1]!;
}

/** The first day of a month as a report's date. */
export function monthStart(month: string): string {
  return `${month}-01`;
}

/** A calendar month in words: the Gregorian ones contracts and reports use, whatever calendar the person reads dates in. */
export function monthName(month: string, locale: string, digits: DigitSystem): string {
  return formatDay(monthStart(month), { locale, calendar: "gregory", digits }, "month");
}

/** The months a contract may start or change with: from two years back to a year ahead, the latest first. */
export function contractMonths(today: string): string[] {
  const nextYear = `${Number(today.slice(0, 4)) + 1}${today.slice(4)}`;
  return recentMonths(nextYear, 37);
}

/** A key for a new kind of work: from its English name, else a number; never one in use. */
export function workTypeKey(name: string, used: readonly string[]): string {
  const base = name.toLowerCase().replace(/[^a-z0-9]+/g, "-").replace(/^-+|-+$/g, "").slice(0, 40).replace(/-+$/, "") || "kind";
  let key = base;
  for (let i = 2; used.includes(key); i++) key = `${base}-${i}`;
  return key;
}

/** The staff page of a ticket. */
export function ticketHref(ticket: Pick<TimeTicket, "id" | "type" | "recordType">): string {
  switch (ticket.type) {
    case "Incident": return `/incidents/${ticket.id}`;
    case "ServiceRequest": return `/requests/${ticket.id}`;
    case "Problem": return `/problems/${ticket.id}`;
    case "Change": return `/changes/${ticket.id}`;
    case "Custom": return `/records/${ticket.recordType ?? ""}/${ticket.id}`;
    default: return `/customer-voice/${ticket.id}`;
  }
}

export interface TimeDisplay {
  locale: string;
  calendar: CalendarSystem;
  digits: DigitSystem;
  timeZone: string;
}
