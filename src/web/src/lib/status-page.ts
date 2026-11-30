/** The public status page (module 26, task N3) as the API returns it. */

export type Bilingual = { en: string | null; ar: string | null };

export type ComponentStatus = "Operational" | "Degraded" | "PartialOutage" | "MajorOutage" | "Maintenance";
export type SubscriptionChannel = "Email" | "Sms" | "WhatsApp";
export type StatusIncidentKind = "Incident" | "Maintenance";
export type StatusIncidentState = "Investigating" | "Identified" | "Monitoring" | "Resolved" | "Scheduled" | "InProgress" | "Completed";

export const componentStatuses: ComponentStatus[] = ["Operational", "Degraded", "PartialOutage", "MajorOutage", "Maintenance"];
export const incidentStates: StatusIncidentState[] = ["Investigating", "Identified", "Monitoring", "Resolved"];
export const maintenanceStates: StatusIncidentState[] = ["Scheduled", "InProgress", "Completed"];

export interface PublicStatusUpdate {
  state: StatusIncidentState;
  body: Bilingual;
  postedAt: string;
}

export interface PublicStatusIncident {
  id: string;
  kind: StatusIncidentKind;
  title: Bilingual;
  state: StatusIncidentState;
  impact: ComponentStatus;
  componentIds: string[];
  startedAt: string;
  scheduledStart: string | null;
  scheduledEnd: string | null;
  resolvedAt: string | null;
  updates: PublicStatusUpdate[];
}

export interface PublicComponent {
  id: string;
  name: Bilingual;
  description: Bilingual;
  status: ComponentStatus;
  days: { date: string; status: ComponentStatus }[];
}

export interface PublicStatus {
  overall: ComponentStatus;
  updatedAt: string;
  groups: { name: Bilingual | null; components: PublicComponent[] }[];
  active: PublicStatusIncident[];
  upcoming: PublicStatusIncident[];
  history: PublicStatusIncident[];
  host: string | null;
  historyFrom: string;
  historyTo: string;
  timeZone: string;
  /** Task N4: how visitors may subscribe. */
  subscriptionChannels: SubscriptionChannel[];
}

export interface PortalOutage {
  id: string;
  kind: StatusIncidentKind;
  title: Bilingual;
  state: StatusIncidentState;
  impact: ComponentStatus;
  components: Bilingual[];
  startedAt: string;
  latestUpdate: Bilingual | null;
  canJoin: boolean;
  joinedNumber: string | null;
}

export interface StatusComponent {
  id: string;
  configurationItemId: string;
  itemNumber: string;
  itemName: string;
  family: string;
  name: Bilingual;
  description: Bilingual;
  group: Bilingual;
  sortOrder: number;
  active: boolean;
  status: ComponentStatus;
  statusChangedAt: string;
  suggestion: { status: ComponentStatus; ticketId: string | null; ticketNumber: string | null; alertGroupId: string | null; suggestedAt: string | null } | null;
  etag: string;
}

export interface StatusIncident {
  id: string;
  kind: StatusIncidentKind;
  title: Bilingual;
  state: StatusIncidentState;
  impact: ComponentStatus;
  components: { id: string; name: Bilingual }[];
  ticketId: string | null;
  ticketNumber: string | null;
  scheduledStart: string | null;
  scheduledEnd: string | null;
  startedAt: string;
  resolvedAt: string | null;
  updates: { id: string; state: StatusIncidentState; body: Bilingual; postedBy: string | null; postedAt: string; fromMajorIncident: boolean }[];
  createdAt: string;
  etag: string;
}

export interface StatusPageSettings {
  enabled: boolean;
  automaticPublishing: boolean;
  host: string | null;
  hosts: string[];
  etag: string;
}

/** Text classes per status, never colour alone: each status is also written out. */
export function statusTone(status: ComponentStatus): string {
  switch (status) {
    case "Operational":
      return "border-ok text-ok";
    case "Maintenance":
      return "border-brand text-brand";
    case "Degraded":
      return "border-warn text-warn";
    default:
      return "border-bad text-bad";
  }
}

/** A cell's fill on the 90-day history. */
export function dayFill(status: ComponentStatus | undefined): string {
  switch (status) {
    case undefined:
    case "Operational":
      return "bg-ok";
    case "Maintenance":
      return "bg-brand";
    case "Degraded":
      return "bg-warn";
    default:
      return "bg-bad";
  }
}

/** Every day from `from` to `to` (ISO dates, inclusive). */
export function daysBetween(from: string, to: string): string[] {
  const days: string[] = [];
  const end = new Date(`${to}T00:00:00Z`);
  for (let d = new Date(`${from}T00:00:00Z`); d <= end && days.length < 400; d.setUTCDate(d.getUTCDate() + 1)) {
    days.push(d.toISOString().slice(0, 10));
  }
  return days;
}
