/**
 * Post-incident reviews (module 24, task P1) as the API returns them. The server is
 * Zelvo.Api/Reviews; keep the two equal.
 */
import type { Bilingual, Locale, Person, TicketState } from "./incidents";
import type { NamedRef } from "./directory";

export type ReviewStatus = "Draft" | "InApproval" | "Approved";
export const reviewStatuses: readonly ReviewStatus[] = ["Draft", "InApproval", "Approved"];

export type ReviewActionKind = "Task" | "Problem" | "Change" | "Improvement";
export const reviewActionKinds: readonly ReviewActionKind[] = ["Task", "Problem", "Change", "Improvement"];

export type ReviewActionState = "Proposed" | "Raised" | "Dismissed";

export type ReviewMode = "Offered" | "Required";

/** The record a timeline entry comes from. */
export interface TimelineSource {
  type: "ticket" | "update" | "comment" | "chat" | "alert" | "alertGroup" | "change" | "child";
  id: string;
  label: string | null;
}

export interface TimelineEntry {
  ref: string;
  at: string;
  kind: string;
  detail: string | null;
  source: TimelineSource;
  hidden?: boolean;
  note?: { en: string | null; ar: string | null } | null;
}

export interface ImpactFacts {
  startedAt: string;
  majorDeclaredAt: string | null;
  resolvedAt: string | null;
  durationMinutes: number | null;
  priority: number;
  major: boolean;
  childIncidents: number;
  requesters: number;
  configurationItems: number;
  services: { id: string; name: string }[];
  peopleAffected: number;
  alerts: number;
  sla: { metric: "Response" | "Resolution"; state: string; breached: boolean; targetMinutes: number | null; elapsedMinutes: number }[];
}

export interface ReviewSummary {
  id: string;
  number: string;
  title: Bilingual;
  status: ReviewStatus;
  language: Locale;
  incident: { id: string; number: string; title: string; state: TicketState; major: boolean; priority: number };
  proposedActions: number;
  openTasks: number;
  createdAt: string;
  updatedAt: string;
  approvedAt: string | null;
}

export interface ReviewLink {
  id: string;
  number: string;
  type: "Problem" | "Change" | string;
  title: string;
  state: TicketState;
}

export interface ReviewAction {
  id: string;
  position: number;
  title: Bilingual;
  description: Bilingual;
  kind: ReviewActionKind;
  state: ReviewActionState;
  ownerGroup: NamedRef | null;
  owner: Person | null;
  dueDate: string | null;
  sources: string[];
  proposedByAi: boolean;
  task: { id: string; state: string; dueAt: string | null; overdue: boolean } | null;
  ticket: ReviewLink | null;
  improvementItem: { id: string; number: string; status: string } | null;
}

export interface Review {
  review: ReviewSummary;
  summary: Bilingual;
  impact: Bilingual;
  rootCause: Bilingual;
  lessons: Bilingual;
  timeline: TimelineEntry[];
  impactFacts: ImpactFacts | null;
  sources: Record<string, string[]>;
  actions: ReviewAction[];
  problems: ReviewLink[];
  changes: ReviewLink[];
  draftedAt: string | null;
  draftedLanguages: string[];
  createdBy: Person | null;
  submittedBy: Person | null;
  submittedAt: string | null;
  returnReason: string | null;
  approvedBy: Person | null;
  mayEdit: boolean;
  mayApprove: boolean;
  mayRaise: boolean;
  etag: string;
}

export interface ReviewPage {
  items: ReviewSummary[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface IncidentReviewState {
  review: ReviewSummary | null;
  canStart: boolean;
  required: boolean;
  notReviewable: "not-major" | "not-resolved" | "not-an-incident" | null;
}

export interface ReviewSettings {
  mode: ReviewMode;
  selfApproval: boolean;
  numberPrefix: string;
}

/** The sections of a review in the order they are shown. */
export const reviewSections = ["summary", "impact", "rootCause", "lessons"] as const;
export type ReviewSection = (typeof reviewSections)[number];

/** The text in the language asked for, else the other. */
export function textIn(text: Bilingual | null | undefined, locale: Locale): string {
  if (!text) return "";
  return (locale === "ar" ? text.ar ?? text.en : text.en ?? text.ar) ?? "";
}

/** The message key of a timeline entry under reviews.entries. */
export function entryKey(entry: TimelineEntry): string {
  return entry.kind === "assigned" && entry.detail === "none" ? "unassigned" : entry.kind;
}

/** Where a timeline entry's source opens, if it has a page of its own. */
export function sourceHref(entry: TimelineEntry, incidentId: string): string | null {
  switch (entry.source.type) {
    case "change": return `/changes/${entry.source.id}`;
    case "child": return `/incidents/${entry.source.id}`;
    case "ticket":
    case "update":
    case "comment": return `/incidents/${incidentId}`;
    case "alertGroup": return "/events";
    default: return null;
  }
}
