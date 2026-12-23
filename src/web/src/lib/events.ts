/** Event management (module 22, task N1): the shapes the API returns. */
import type { Page } from "@/lib/channels";

export const alertSeverities = ["Critical", "High", "Medium", "Low", "Info"] as const;
export type AlertSeverity = (typeof alertSeverities)[number];
export type AlertState = "Firing" | "Acknowledged" | "Cleared" | "Suppressed";
export type AlertGroupState = "Open" | "Acknowledged" | "Cleared";
export type AlertGroupOutcome = "Unmatched" | "Incident" | "Waiting" | "Notified" | "Ignored" | "Suppressed" | "Runbook";
export type CiMatch = "None" | "Linked" | "Ambiguous";
export const eventRuleActions = ["CreateIncident", "AddToIncident", "Notify", "Ignore", "RunRunbook"] as const;
export type EventRuleAction = (typeof eventRuleActions)[number];

export interface EventItem {
  id: string;
  number: string;
  name: string;
}

export interface EventTicket {
  id: string;
  number: string;
  title: string;
  state: string;
}

export interface AlertGroup {
  id: string;
  title: string;
  severity: AlertSeverity;
  state: AlertGroupState;
  outcome: AlertGroupOutcome;
  root: EventItem | null;
  host: string | null;
  rule: { id: string; name: { en: string | null; ar: string | null } } | null;
  ticket: EventTicket | null;
  closeOnClear: boolean;
  alertCount: number;
  openCount: number;
  sources: string[];
  items: EventItem[];
  acknowledged: { at: string; by: string | null; note: string | null } | null;
  openedAt: string;
  lastAlertAt: string;
  clearedAt: string | null;
  etag: string;
  /** Task N2: the maintenance windows its suppressed alerts came in. */
  windows?: MaintenanceWindowRef[];
}

export interface MaintenanceWindowRef {
  id: string | null;
  changeId: string | null;
  changeNumber: string | null;
  title: string;
}

/** Task N2: a maintenance window, manual (with an id) or opened by a change. */
export interface MaintenanceWindow {
  id: string | null;
  changeId: string | null;
  changeNumber: string | null;
  title: { en: string | null; ar: string | null };
  reason: string | null;
  startsAt: string;
  /** Null for a change being implemented: until it is implemented. */
  endsAt: string | null;
  active: boolean;
  items: EventItem[];
  classIds: string[];
  etag: string | null;
}

export interface Alert {
  id: number;
  sourceId: string;
  sourceName: string;
  key: string;
  state: AlertState;
  severity: AlertSeverity;
  severityText: string | null;
  summary: string;
  description: string | null;
  host: string | null;
  ipAddress: string | null;
  resourceId: string | null;
  labels: Record<string, string>;
  item: EventItem | null;
  ciMatch: CiMatch;
  count: number;
  flapCount: number;
  firstSeenAt: string;
  lastSeenAt: string;
  clearedAt: string | null;
  groupId: string | null;
  ticketId: string | null;
  /** Task N2. */
  suppressedBy?: MaintenanceWindowRef | null;
}

export interface AlertGroupDetail {
  group: AlertGroup;
  alerts: Alert[];
}

export type AlertGroupPage = Page<AlertGroup>;

export interface EventCondition {
  field: string;
  op: string;
  value: unknown;
}

export interface EventRule {
  id: string;
  name: { en: string | null; ar: string | null };
  position: number;
  active: boolean;
  match: "All" | "Any";
  conditions: EventCondition[];
  action: EventRuleAction;
  groupId: string | null;
  categoryId: string | null;
  locationId: string | null;
  priority: number | null;
  recipients: string[];
  closeOnClear: boolean;
  /** Task R2: the runbook to run. */
  runbookId?: string | null;
  updatedAt: string;
  etag: string;
}

export interface EventSettings {
  groupingWindowMinutes: number;
  flapMinutes: number;
}

/** Condition fields of event rules and the operators each takes. */
export const conditionFields = ["source", "severity", "label", "ciClass", "businessService", "title", "host", "timeOfDay"] as const;
export type ConditionField = (typeof conditionFields)[number];

export function operatorsOf(field: ConditionField): string[] {
  switch (field) {
    case "source":
    case "ciClass":
    case "businessService":
      return ["in", "notIn"];
    case "severity":
      return ["gte", "lte", "in", "notIn"];
    case "timeOfDay":
      return ["between"];
    default:
      return ["eq", "neq", "contains", "empty", "notEmpty"];
  }
}

/** The editor's field of a stored condition (labels are stored as `label.<name>`). */
export function fieldOf(condition: EventCondition): { field: ConditionField; label: string } {
  if (condition.field.startsWith("label.")) return { field: "label", label: condition.field.slice(6) };
  return { field: (conditionFields as readonly string[]).includes(condition.field) ? (condition.field as ConditionField) : "title", label: "" };
}

/** A blank condition of a field. */
export function emptyCondition(field: ConditionField): EventCondition {
  switch (field) {
    case "severity":
      return { field, op: "gte", value: "High" };
    case "timeOfDay":
      return { field, op: "between", value: { from: "08:00", to: "17:00", days: [] } };
    case "source":
    case "ciClass":
    case "businessService":
      return { field, op: "in", value: [] };
    case "label":
      return { field: "label.", op: "eq", value: "" };
    default:
      return { field, op: "contains", value: "" };
  }
}

/** Tailwind classes per severity (text and border; colour is never the only sign: the word is shown too). */
export function severityClass(severity: AlertSeverity): string {
  switch (severity) {
    case "Critical":
      return "border-bad text-bad";
    case "High":
      return "border-warn text-warn";
    default:
      return "border-line text-ink";
  }
}
