/**
 * Server-side scripts (task X1, module 28) as the API returns them: scripts with their approved
 * version, draft, history, secret names and schedule; runs; and the editor's options. The server
 * is Zelvo.Api/Scripts; keep the two equal.
 */
import type { Bilingual } from "./incidents";

export type ScriptFieldType = "Text" | "Number" | "Boolean" | "Json";

export interface ScriptField {
  key: string;
  label: { en: string | null; ar: string | null };
  type: ScriptFieldType;
  required: boolean;
}

export type ScriptVersionState = "Draft" | "Approved" | "Superseded" | "Discarded";

export interface ScriptVersion {
  id: string;
  number: number;
  state: ScriptVersionState;
  source: "Manual" | "AppPackage";
  code: string;
  inputs: ScriptField[];
  outputs: ScriptField[];
  hosts: string[];
  roleId: string;
  roleKey: string | null;
  roleName: Bilingual | null;
  scopes: string[];
  timeoutSeconds: number;
  createdBy: string | null;
  createdAt: string;
  updatedBy: string | null;
  updatedAt: string;
  approvedBy: string | null;
  approvedAt: string | null;
  problems: string[];
  canApprove: boolean;
}

export type ScheduleKind = "None" | "Minutes" | "Daily" | "Weekly" | "Monthly";

export interface ScriptSchedule {
  kind: ScheduleKind;
  every: number | null;
  time: string | null;
  day: number | null;
  input: Record<string, unknown>;
  nextRunAt: string | null;
}

export interface Script {
  id: string;
  key: string;
  name: Bilingual;
  description: Bilingual;
  active: boolean;
  apiClientId: string;
  schedule: ScriptSchedule;
  lastRunAt: string | null;
  appId: string | null;
  current: ScriptVersion | null;
  draft: ScriptVersion | null;
  versions: { id: string; number: number; state: ScriptVersionState; source: string; createdAt: string; approvedAt: string | null; approvedBy: string | null }[];
  secrets: { name: string; updatedAt: string }[];
  etag: string;
}

export interface ScriptSummary {
  id: string;
  key: string;
  name: Bilingual;
  active: boolean;
  approvedVersion: number | null;
  draftVersion: number | null;
  scheduleKind: ScheduleKind;
  nextRunAt: string | null;
  lastRunAt: string | null;
  appId: string | null;
}

export type RunTrigger = "Test" | "Manual" | "Workflow" | "Schedule" | "Action";
export type RunStatus = "Queued" | "Running" | "Succeeded" | "Failed";

export interface ScriptRunSummary {
  id: string;
  versionNumber: number | null;
  trigger: RunTrigger;
  dryRun: boolean;
  status: RunStatus;
  code: string | null;
  durationMs: number | null;
  ticketId: string | null;
  createdAt: string;
  finishedAt: string | null;
}

export interface ScriptRun extends ScriptRunSummary {
  scriptId: string;
  versionId: string | null;
  error: string | null;
  input: Record<string, unknown>;
  output: Record<string, unknown> | null;
  log: { level: "info" | "warn" | "error"; message: string; atMs: number }[];
  memoryBytes: number | null;
  hostCalls: number | null;
  startedAt: string | null;
}

export interface ScriptOptions {
  roles: { id: string; key: string; name: Bilingual; permissions: string[] }[];
  scopes: string[];
  maxTimeoutSeconds: number;
  maxHosts: number;
  maxSecrets: number;
}

export interface ScriptSettings {
  selfApproval: boolean;
  runsPerMinute: number;
}

/** Keys of scripts: lower-case letters, digits and hyphens. */
export const scriptKeyPattern = /^[a-z]([a-z0-9-]{0,38}[a-z0-9])?$/;

/** Keys of inputs and outputs: a letter, then letters and digits. */
export const fieldKeyPattern = /^[a-zA-Z][a-zA-Z0-9]{0,39}$/;

/** Names of secrets. */
export const secretNamePattern = /^[A-Za-z][A-Za-z0-9_]{0,63}$/;

/** Exact host names zelvo.http may call (no wildcards, addresses or paths). */
export const hostPattern = /^(?=.{1,253}(:\d{1,5})?$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z][a-z0-9-]{0,61}[a-z0-9](:\d{1,5})?$/;

/** The code of a new script. */
export const starterCode = `/**
 * @param {{ ticket?: { id: string, number: string, type: string } }} input
 */
function run(input) {
  zelvo.log.info('Started');
  return { done: true };
}
`;

/** Hosts typed one per line, cleaned; null when one is not a host name. */
export function parseHosts(text: string): string[] | null {
  const hosts = text
    .split(/[\s,]+/)
    .map((h) => h.trim().toLowerCase())
    .filter((h) => h.length > 0);
  return hosts.every((h) => hostPattern.test(h)) ? [...new Set(hosts)] : null;
}

/** Input typed as JSON for a test run: an object, or null when it is not one. */
export function parseInput(text: string): Record<string, unknown> | null {
  if (!text.trim()) return {};
  try {
    const value: unknown = JSON.parse(text);
    return value !== null && typeof value === "object" && !Array.isArray(value) ? (value as Record<string, unknown>) : null;
  } catch {
    return null;
  }
}

/** Why fields cannot be saved, or null. */
export function fieldsProblem(fields: ScriptField[]): "key" | "duplicate" | null {
  if (fields.some((f) => !fieldKeyPattern.test(f.key))) return "key";
  return new Set(fields.map((f) => f.key)).size === fields.length ? null : "duplicate";
}
