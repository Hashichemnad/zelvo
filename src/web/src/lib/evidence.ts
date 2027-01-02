/** The ISO/IEC 20000-1 evidence report (module 32, task Q2), as the API returns it, and its quarters. */
import type { ReportName } from "./reports";

export type EvidenceUnit = "Count" | "Percent" | "Minutes" | "Hours";

export interface EvidenceApproval {
  action: string;
  /** Null for the customer, and for people whose data was erased. */
  by: string | null;
  at: string | null;
  note: string | null;
}

export interface EvidenceSample {
  kind: string;
  number: string | null;
  title: ReportName;
  state: string | null;
  at: string | null;
  /** The record's page, after the language; null without one. */
  path: string | null;
  approvals: EvidenceApproval[];
  /** How many people hold a role. */
  people: number | null;
}

export interface EvidenceSection {
  key: string;
  clauses: string[];
  figures: { key: string; value: number | null; unit: EvidenceUnit }[];
  /** Null when the reader may not read this kind of record. */
  samples: EvidenceSample[] | null;
}

export interface EvidenceAudit {
  valid: boolean;
  eventsChecked: number;
  firstInvalidSequence: number | null;
  verifiedAt: string;
  verifiedBy: string | null;
}

export interface EvidenceReport {
  from: string;
  to: string;
  sections: EvidenceSection[];
  /** The last verification of the audit log; null before the first. */
  audit: EvidenceAudit | null;
}

export interface Quarter {
  year: number;
  quarter: number;
  from: string;
  to: string;
}

const iso = (date: Date) => date.toISOString().slice(0, 10);

/** The last complete quarters before `today` (yyyy-MM-dd) and the current one, the latest first. */
export function recentQuarters(today: string, count = 9): Quarter[] {
  const index = Number(today.slice(0, 4)) * 4 + Math.floor((Number(today.slice(5, 7)) - 1) / 3);
  return Array.from({ length: count }, (_, i) => {
    const at = index - i;
    const year = Math.floor(at / 4);
    const quarter = (at % 4) + 1;
    return { year, quarter, from: iso(new Date(Date.UTC(year, (quarter - 1) * 3, 1))), to: iso(new Date(Date.UTC(year, quarter * 3, 0))) };
  });
}
