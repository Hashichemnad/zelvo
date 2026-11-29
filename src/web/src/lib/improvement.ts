/**
 * Continual improvement (module 25, task P2) as the API returns it: customer voice themes with
 * their trends and the continual improvement register. The server is Zelvo.Api/Improvement; keep
 * the two equal.
 */
import type { Bilingual, Person, TicketState } from "./incidents";
import type { NamedRef } from "./directory";

export type VoiceThemeStatus = "Open" | "Dismissed" | "Merged";
export const voiceThemeStatuses: readonly VoiceThemeStatus[] = ["Open", "Dismissed", "Merged"];

export type ImprovementStatus = "Proposed" | "Approved" | "InProgress" | "Done" | "Rejected";
export const improvementStatuses: readonly ImprovementStatus[] = ["Proposed", "Approved", "InProgress", "Done", "Rejected"];

export type ImprovementSource = "Theme" | "Suggestion" | "Complaint" | "Problem" | "Review" | "Survey" | "Manual";
export const improvementSources: readonly ImprovementSource[] = ["Theme", "Suggestion", "Complaint", "Problem", "Review", "Survey", "Manual"];

export interface VoiceTheme {
  id: string;
  status: VoiceThemeStatus;
  title: Bilingual;
  description: Bilingual;
  confidence: number | null;
  recordCount: number;
  complaints: number;
  suggestions: number;
  windowStart: string;
  windowEnd: string;
  editedByPerson: boolean;
  mergedIntoId: string | null;
  dismissReason: string | null;
  decidedBy: Person | null;
  decidedAt: string | null;
  etag: string;
  createdAt: string;
  updatedAt: string;
}

export interface VoiceThemeRecord {
  id: string;
  number: string;
  type: "Complaint" | "Suggestion";
  title: string;
  state: TicketState;
  channel: string;
  review: "UnderReview" | "Accepted" | "Implemented" | "Declined" | null;
  anonymous: boolean;
  createdAt: string;
  addedAt: string;
}

export interface ThemeNamedCount {
  id: string | null;
  name: Bilingual | null;
  count: number;
}

export interface VoiceThemeTrend {
  id: string;
  title: Bilingual;
  records: number;
  complaints: number;
  suggestions: number;
  months: { month: string; count: number }[];
  byService: ThemeNamedCount[];
  byChannel: { key: string; count: number }[];
  byDepartment: ThemeNamedCount[];
}

export interface VoiceThemeTrends {
  from: string;
  to: string;
  months: string[];
  themes: VoiceThemeTrend[];
}

export interface ImprovementItemRef {
  id: string;
  number: string;
  title: Bilingual;
  status: ImprovementStatus;
}

export interface VoiceThemeDetail {
  theme: VoiceTheme;
  records: VoiceThemeRecord[] | null;
  items: ImprovementItemRef[];
  trend: VoiceThemeTrend | null;
}

export interface VoiceThemePage {
  items: VoiceTheme[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface VoiceThemeRun {
  made: number;
  joined: number;
  skipped: "off" | "ai-off" | "limit-reached" | string | null;
}

export interface VoiceThemeSettings {
  enabled: boolean;
  windowDays: number;
  minimumRecords: number;
  aiAvailable: boolean;
  aiReason: string | null;
}

export interface ImprovementLink {
  id: string;
  number: string;
  type: string;
  title: string;
  state: TicketState;
  review: VoiceThemeRecord["review"];
  outcome: "Successful" | "SuccessfulWithProblems" | "Failed" | "BackedOut" | null;
  linkedAt: string;
}

export interface ImprovementItem {
  id: string;
  number: string;
  title: Bilingual;
  description: Bilingual;
  source: ImprovementSource;
  status: ImprovementStatus;
  nextStatuses: ImprovementStatus[];
  theme: { id: string; title: Bilingual } | null;
  owner: Person | null;
  ownerGroup: NamedRef | null;
  targetDate: string | null;
  rejectionReason: string | null;
  benefitExpected: Bilingual;
  benefitAchieved: Bilingual;
  linkCount: number;
  links: ImprovementLink[] | null;
  createdBy: Person | null;
  etag: string;
  createdAt: string;
  updatedAt: string;
  completedAt: string | null;
}

export interface ImprovementItemPage {
  items: ImprovementItem[];
  page: number;
  pageSize: number;
  totalCount: number;
}

/** A bilingual value in the reader's language, else the other one. */
export function textIn(text: Bilingual | null | undefined, locale: "en" | "ar"): string {
  if (!text) return "";
  return (locale === "ar" ? text.ar ?? text.en : text.en ?? text.ar) ?? "";
}

/** Whether a target date (yyyy-MM-dd) has passed while the item is still to be done. */
export function isOverdue(item: Pick<ImprovementItem, "targetDate" | "status">, today: string): boolean {
  return item.targetDate !== null && item.targetDate < today && (item.status === "Proposed" || item.status === "Approved" || item.status === "InProgress");
}

/** The link a linked record opens, by its type. */
export function recordHref(link: { id: string; type: string }): string {
  switch (link.type) {
    case "Incident": return `/incidents/${link.id}`;
    case "ServiceRequest": return `/requests/${link.id}`;
    case "Problem": return `/problems/${link.id}`;
    case "Change": return `/changes/${link.id}`;
    case "Complaint":
    case "Inquiry":
    case "Suggestion": return `/customer-voice/${link.id}`;
    default: return `/my-tickets`;
  }
}
