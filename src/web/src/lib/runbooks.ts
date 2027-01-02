/**
 * Runbooks (module 29, task R1) as the API returns them: runbooks with their versions and steps,
 * runs with each step's request and output, and what steps can use. The server is
 * Zelvo.Api/Runbooks; keep the two equal.
 */
import type { NamedRef } from "./directory";
import type { AlertSeverity, EventCondition } from "./events";
import type { Bilingual } from "./incidents";
import type { ScriptField, ScriptFieldType } from "./scripts";
import type { BadgeTone } from "@/components/ui/Badge";

export interface Names {
  en?: string | null;
  ar?: string | null;
}

export const stepTypes = ["Script", "Connector", "Mcp", "Automation", "Check", "Wait", "Confirm"] as const;
export type StepType = (typeof stepTypes)[number];
export const operators = ["Equals", "NotEquals", "Contains", "NotContains", "GreaterThan", "LessThan", "Empty", "NotEmpty"] as const;
export type Operator = (typeof operators)[number];
export const risks = ["Low", "Medium", "High"] as const;
export type Risk = (typeof risks)[number];

export interface Condition {
  source: string;
  operator: Operator;
  value?: string | null;
}

export interface RunbookStep {
  key: string;
  type: StepType;
  name: Names;
  timeoutSeconds?: number | null;
  inputs?: Record<string, string>;
  script?: { scriptId: string; versionId?: string | null } | null;
  connector?: { connectorId: string; operation: string; pin?: string | null } | null;
  mcp?: { serverId: string; tool: string; changesData?: boolean; pin?: string | null } | null;
  automation?: {
    connectorId: string; start: string; status: string; output?: string | null; statusResult: string;
    succeeded?: string[] | null; failed?: string[] | null; pollSeconds: number; pin?: string | null;
  } | null;
  check?: { condition: Condition; attempts: number; delaySeconds: number } | null;
  waitSeconds?: number | null;
  message?: Names | null;
  failWhen?: Condition | null;
  continueOnFailure?: boolean;
  rollback?: RunbookStep | null;
  sampleOutput?: Record<string, string>;
}

export interface RunbookInput {
  key: string;
  label: Names;
  type: ScriptFieldType;
  required: boolean;
  default?: string | null;
}

export interface RunbookProblem {
  step: string | null;
  code: string;
  detail: string | null;
}

export type VersionState = "Draft" | "Approved" | "Superseded" | "Discarded";
/** Task R2: when a runbook may start by itself, and within which limits. */
export interface RunbookTrigger {
  kind: "Alert" | "Incident";
  match: "All" | "Any";
  conditions: EventCondition[];
}

export interface RunbookAutomatic {
  triggers: RunbookTrigger[];
  startItself: boolean;
  inMaintenance: boolean;
  perItemPerHour: number;
  atATime: number;
  pauseAfterFailures: number;
  verifyMinutes: number;
}

export const automaticDefault: RunbookAutomatic = { triggers: [], startItself: false, inMaintenance: false, perItemPerHour: 3, atATime: 2, pauseAfterFailures: 3, verifyMinutes: 10 };

export type RunStatus = "WaitingApproval" | "Verifying" | "Rejected" | "Expired" | "Queued" | "Running" | "WaitingForPerson" | "RollingBack" | "Succeeded" | "Failed" | "RolledBack" | "Stopped";
export const runStatuses: RunStatus[] = ["WaitingApproval", "Queued", "Running", "WaitingForPerson", "RollingBack", "Verifying", "Succeeded", "Failed", "RolledBack", "Stopped", "Rejected", "Expired"];
export type RunStepStatus = "Pending" | "Running" | "Waiting" | "WaitingForPerson" | "Succeeded" | "Failed" | "Skipped";

export interface PersonRef {
  id: string;
  displayName: string | null;
}

export interface ItemRef {
  id: string;
  number: string;
  name: string;
}

export interface TicketRef {
  id: string;
  number: string;
  title: string;
}

export interface RunbookSummary {
  id: string;
  number: string;
  key: string;
  name: Bilingual;
  active: boolean;
  approvedVersion: number | null;
  risk: Risk | null;
  changesSystems: boolean;
  draftVersion: number | null;
  lastRunId: string | null;
  lastRunStatus: RunStatus | null;
  lastRunAt: string | null;
}

export interface RunbookVersion {
  id: string;
  number: number;
  state: VersionState;
  source: "Manual" | "ConnectorPackage";
  classes: NamedRef[];
  configurationItems: ItemRef[];
  groups: NamedRef[];
  inputs: RunbookInput[];
  steps: RunbookStep[];
  stepTargets: { key: string; name: string }[];
  changesSystems: boolean;
  changeTemplate: NamedRef | null;
  proposedRisk: Risk;
  automatic?: RunbookAutomatic | null;
  risk: Risk | null;
  contentHash: string;
  problems: RunbookProblem[];
  dryRun: { id: string; number: string; status: RunStatus; createdAt: string } | null;
  canApprove: boolean;
  createdBy: PersonRef | null;
  createdAt: string;
  updatedBy: PersonRef | null;
  updatedAt: string;
  approvedBy: PersonRef | null;
  approvedAt: string | null;
}

export interface Runbook {
  id: string;
  number: string;
  key: string;
  name: Bilingual;
  description: Bilingual;
  active: boolean;
  lastRunAt: string | null;
  current: RunbookVersion | null;
  draft: RunbookVersion | null;
  versions: { id: string; number: number; state: VersionState; source: string; risk: Risk | null; createdAt: string; approvedAt: string | null; approvedBy: PersonRef | null }[];
  createdAt: string;
  updatedAt: string;
  etag: string;
  /** Task R2: its automatic runs are paused, by a person or (without one) after repeated failures. */
  automaticPausedAt?: string | null;
  automaticPausedBy?: PersonRef | null;
}

export type RunTrigger = "Manual" | "DryRun" | "Alert" | "Incident" | "EventRule" | "WorkflowRule" | "Ai";

export interface RunSummary {
  id: string;
  number: string;
  runbook: NamedRef;
  version: number;
  risk: Risk | null;
  trigger: RunTrigger;
  rule?: NamedRef | null;
  verifyUntil?: string | null;
  dryRun: boolean;
  status: RunStatus;
  ticket: TicketRef | null;
  alertGroup: { id: string; title: string } | null;
  configurationItem: ItemRef | null;
  change: TicketRef | null;
  requestedBy: PersonRef | null;
  code: string | null;
  error: string | null;
  createdAt: string;
  startedAt: string | null;
  finishedAt: string | null;
}

export interface RunStep {
  id: string;
  phase: "Forward" | "Rollback";
  position: number;
  key: string;
  name: Bilingual;
  type: StepType | null;
  status: RunStepStatus;
  attempts: number;
  request: string | null;
  output: Record<string, string | null>;
  externalReference: string | null;
  message: Bilingual | null;
  decidedBy: PersonRef | null;
  code: string | null;
  error: string | null;
  startedAt: string | null;
  finishedAt: string | null;
}

export interface Run {
  run: RunSummary;
  input: Record<string, unknown>;
  inputs: RunbookInput[];
  steps: RunStep[];
  stopRequestedBy: PersonRef | null;
  canStop: boolean;
  canConfirm: boolean;
}

export interface Paged<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface RunbookChoice {
  id: string;
  number: string;
  name: Bilingual;
  description: Bilingual;
  risk: Risk;
  changesSystems: boolean;
  steps: number;
  inputs: RunbookInput[];
  values: Record<string, unknown>;
  configurationItems: ItemRef[];
  configurationItemId: string | null;
  needsItem: boolean;
}

export interface OperationPart {
  key: string;
  name: Bilingual;
  method: string;
  inputs: string[];
  results: string[];
  givesReference: boolean;
}

export interface RunbookParts {
  scripts: { id: string; key: string; name: Bilingual; version: number; inputs: ScriptField[]; outputs: ScriptField[] }[];
  connectors: { id: string; name: string; operations: OperationPart[] }[];
  mcpServers: { id: string; name: string; tools: { name: string; title: string | null; description: string | null; changesData: boolean; inputs: string[] }[] }[];
  changeTemplates: NamedRef[];
}

export interface RunbookSettings {
  selfApproval: boolean;
  /** Task R2: the kill switch, the organisation's limit and whether the AI's choice may start. */
  pauseAll: boolean;
  runsPerHour: number;
  aiMayStartLowRisk: boolean;
}

export interface RunbookAutomationSummary {
  pauseAll: boolean;
  runsLastHour: number;
  runsPerHour: number;
  paused: { id: string; number: string; name: Bilingual; pausedAt: string; afterFailures: boolean }[];
}

/** The AI's suggestion of an approved runbook. */
export interface RunbookSuggestion {
  id: string;
  runbook: NamedRef;
  runbookNumber: string;
  risk: Risk;
  changesSystems: boolean;
  inputs: RunbookInput[];
  values: Record<string, unknown>;
  reason: string;
  confidence: number;
  createdAt: string;
}

/** What the approver of a run looks at. */
export interface RunbookApproval {
  run: Run;
  preview: Run | null;
  description: Bilingual;
  alerts: { id: number; summary: string; severity: AlertSeverity; state: string; host: string | null; firstSeenAt: string }[];
  impact: { impact: { items: { node: ItemRef }[] }; assetUsers: number; peopleCount: number } | null;
  otherApprovals: { permission: string; status: string; decidedBy: PersonRef | null }[];
}

/** What a run is for: at least one is given. */
export interface RunTarget {
  ticketId?: string;
  alertGroupId?: string;
  configurationItemId?: string;
}

export function isOver(status: RunStatus): boolean {
  return ["Succeeded", "Failed", "RolledBack", "Stopped", "Rejected", "Expired"].includes(status);
}

export const runTones: Record<RunStatus, BadgeTone> = {
  WaitingApproval: "warn", Verifying: "brand", Rejected: "neutral", Expired: "neutral", Queued: "neutral", Running: "brand", WaitingForPerson: "warn", RollingBack: "warn", Succeeded: "ok", Failed: "bad", RolledBack: "bad", Stopped: "neutral",
};

export const stepTones: Record<RunStepStatus, BadgeTone> = {
  Pending: "neutral", Running: "brand", Waiting: "brand", WaitingForPerson: "warn", Succeeded: "ok", Failed: "bad", Skipped: "neutral",
};

export const riskTones: Record<Risk, BadgeTone> = { Low: "ok", Medium: "warn", High: "bad" };

/** Whether the person may open the runbook pages. */
export function canSeeRunbooks(permissions: readonly string[]): boolean {
  return ["runbooks.run", "runbooks.manage", "runbooks.approve"].some((p) => permissions.includes(p));
}

/** The input keys a step's operation, script or tool takes, as the editor offers them. */
export function inputKeysOf(step: RunbookStep, parts: RunbookParts): string[] {
  switch (step.type) {
    case "Script":
      return parts.scripts.find((s) => s.id === step.script?.scriptId)?.inputs.map((i) => i.key) ?? [];
    case "Connector":
      return operationOf(parts, step.connector?.connectorId, step.connector?.operation)?.inputs ?? [];
    case "Mcp":
      return parts.mcpServers.find((s) => s.id === step.mcp?.serverId)?.tools.find((x) => x.name === step.mcp?.tool)?.inputs ?? [];
    case "Automation":
      // The job's id is the engine's to give.
      return [...new Set([step.automation?.start, step.automation?.status, step.automation?.output]
        .flatMap((key) => operationOf(parts, step.automation?.connectorId, key)?.inputs ?? []))].filter((key) => key !== "jobId");
    default:
      return [];
  }
}

/** The output keys of a step, for conditions and later steps' inputs. */
export function outputKeysOf(step: RunbookStep, parts: RunbookParts): string[] {
  switch (step.type) {
    case "Script":
      return parts.scripts.find((s) => s.id === step.script?.scriptId)?.outputs.map((o) => o.key) ?? [];
    case "Connector":
      return [...(operationOf(parts, step.connector?.connectorId, step.connector?.operation)?.results ?? []), "httpStatus"];
    case "Mcp":
      return ["text"];
    case "Automation":
      return [...new Set(["jobId", ...[step.automation?.start, step.automation?.status, step.automation?.output]
        .flatMap((key) => operationOf(parts, step.automation?.connectorId, key)?.results ?? [])])];
    default:
      return [];
  }
}

export function operationOf(parts: RunbookParts, connectorId: string | undefined, key: string | null | undefined): OperationPart | undefined {
  return parts.connectors.find((c) => c.id === connectorId)?.operations.find((o) => o.key === key);
}

/** The values a step's texts may use: the run's own and the outputs of the steps before it. */
export function placeholdersFor(steps: RunbookStep[], index: number, inputs: RunbookInput[], parts: RunbookParts): string[] {
  return [
    ...inputs.filter((i) => i.key).map((i) => `input.${i.key}`),
    "item.name", "item.number", "incident.number", "incident.title", "alert.title", "alert.severity", "alert.host", "person.name", "run.number",
    ...steps.slice(0, index).flatMap((s) => outputKeysOf(s, parts).map((key) => `step.${s.key}.${key}`)),
  ];
}

/** A new step with a key no other step has. */
export function newStep(type: StepType, steps: RunbookStep[]): RunbookStep {
  const taken = new Set(steps.map((s) => s.key));
  let n = steps.length + 1;
  while (taken.has(`step${n}`)) n++;
  const step: RunbookStep = { key: `step${n}`, type, name: { en: null, ar: null }, inputs: {}, sampleOutput: {} };
  if (type === "Wait") return { ...step, waitSeconds: 60 };
  if (type === "Confirm") return { ...step, message: { en: null, ar: null } };
  if (type === "Check") return { ...step, check: { condition: { source: "", operator: "Equals", value: "" }, attempts: 1, delaySeconds: 30 } };
  return step;
}

/** Moves the step at `index` one place up (-1) or down (1); the same list when it cannot move. */
export function moveStep<T>(steps: T[], index: number, by: -1 | 1): T[] {
  const to = index + by;
  if (to < 0 || to >= steps.length) return steps;
  const next = [...steps];
  [next[index], next[to]] = [next[to]!, next[index]!];
  return next;
}

/** An input's text as the API's typed value; undefined when left empty. */
export function typedInput(type: ScriptFieldType, text: string): unknown {
  if (type === "Boolean") return text === "true";
  if (!text.trim()) return undefined;
  if (type === "Number") return Number.isFinite(Number(text)) ? Number(text) : text;
  if (type === "Json") {
    try {
      return JSON.parse(text) as unknown;
    } catch {
      return text;
    }
  }
  return text;
}

/** What a form's texts are sent as; empty ones are left out, so the runbook's defaults apply. */
export function typedInputs(inputs: RunbookInput[], values: Record<string, string>): Record<string, unknown> {
  return Object.fromEntries(inputs.map((i) => [i.key, typedInput(i.type, values[i.key] ?? "")]).filter(([, v]) => v !== undefined));
}

/** The defaults a dry run of a draft starts with. One that comes from the record a run is for has nothing to come from here. */
export function dryRunDefaults(inputs: RunbookInput[]): Record<string, string> {
  return Object.fromEntries(inputs.map((i) => [i.key, i.default && !i.default.includes("{{") ? i.default : ""]));
}
