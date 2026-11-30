/**
 * Experience surveys and experience targets (XLAs) (module 25, task P3) as the API returns them.
 * The server is Zelvo.Api/Improvement (SurveyEndpoints, ExperienceTargetEndpoints) and
 * Zelvo.Tickets/Reports (ReportBuilder.Experience); keep them equal.
 */
import type { Bilingual } from "./incidents";
import type { FieldType, ResolvedField } from "./forms/types";

export type SurveyTrigger = "AfterResolution" | "Audience";
export type SurveyFrequency = "Once" | "Days" | "Weeks" | "Months";
export const surveyFrequencies: readonly SurveyFrequency[] = ["Once", "Days", "Weeks", "Months"];

export type ExperienceMetric = "Happiness" | "SurveyScore" | "Effort" | "ReopenRate" | "FirstContactRate";
export const experienceMetrics: readonly ExperienceMetric[] = ["Happiness", "SurveyScore", "Effort", "ReopenRate", "FirstContactRate"];
export type ExperiencePeriod = "Month" | "Quarter";

export interface Survey {
  id: string;
  name: Bilingual;
  intro: Bilingual;
  formId: string;
  formKey: string;
  formName: Bilingual | null;
  trigger: SurveyTrigger;
  active: boolean;
  anonymous: boolean;
  samplePercent: number;
  filters: { recordTypes: string[]; serviceIds: string[]; groupIds: string[] };
  audience: { groupIds: string[]; roleKeys: string[]; departmentIds: string[]; customerGroupIds: string[] };
  frequency: SurveyFrequency;
  interval: number;
  nextRunAt: string | null;
  expiryDays: number;
  scoreField: string | null;
  effortField: string | null;
  followUpBelow: number | null;
  sent: number;
  answers: number;
  etag: string;
  createdAt: string;
  updatedAt: string;
}

export interface MySurvey {
  invitationId: string;
  name: Bilingual;
  anonymous: boolean;
  ticketNumber: string | null;
  sentAt: string;
  expiresAt: string;
}

export interface MySurveyForm {
  invitationId: string;
  name: Bilingual;
  intro: Bilingual;
  anonymous: boolean;
  ticketNumber: string | null;
  ticketTitle: string | null;
  expiresAt: string;
  form: {
    form: { id: string; key: string; versionId: string; versionNumber: number } | null;
    fields: ResolvedField[];
    defaults: Record<string, unknown>;
    references: unknown;
  };
}

export interface SurveyQuestionResult {
  key: string;
  label: Bilingual;
  type: FieldType;
  answered: number;
  average: number | null;
  counts: { value: string; label: Bilingual | null; count: number }[];
  texts: string[];
}

export interface SurveyGroupResult {
  key: string;
  id: string | null;
  name: Bilingual | null;
  responses: number;
  averageScore: number | null;
  averageEffort: number | null;
}

export interface SurveyResults {
  id: string;
  from: string;
  to: string;
  responses: number;
  averageScore: number | null;
  netScore: number | null;
  averageEffort: number | null;
  questions: SurveyQuestionResult[];
  byService: SurveyGroupResult[];
  byGroup: SurveyGroupResult[];
  byMonth: SurveyGroupResult[];
}

export interface ExperienceTarget {
  id: string;
  name: Bilingual;
  metric: ExperienceMetric;
  higherIsBetter: boolean;
  surveyId: string | null;
  surveyName: Bilingual | null;
  recordType: string | null;
  serviceId: string | null;
  serviceName: Bilingual | null;
  target: number;
  period: ExperiencePeriod;
  active: boolean;
  etag: string;
}

/** An experience target's result for a period (in /reports/sla and /reports/experience). */
export interface XlaResult {
  id: string;
  name: { en: string | null; ar: string | null };
  metric: ExperienceMetric;
  surveyId: string | null;
  recordType: string | null;
  serviceId: string | null;
  target: number;
  higherIsBetter: boolean;
  value: number | null;
  count: number;
  met: boolean | null;
}

export interface ExperienceReport {
  from: string;
  to: string;
  met: number;
  missed: number;
  targets: { total: XlaResult; period: ExperiencePeriod; periods: { period: string; value: number | null; count: number; met: boolean | null }[] }[];
  surveys: { id: string; name: { en: string | null; ar: string | null }; responses: number; averageScore: number | null; netScore: number | null; averageEffort: number | null }[];
}

/** Whether a metric is a 0–10 or 1–5 average (else a percentage). */
export function isAverage(metric: ExperienceMetric): boolean {
  return metric === "SurveyScore" || metric === "Effort";
}

/** The highest target a metric takes. */
export function maxTarget(metric: ExperienceMetric): number {
  return metric === "SurveyScore" ? 10 : metric === "Effort" ? 5 : 100;
}
