/** Settings → AI → Virtual agent actions (module 23, task V2): types of the API's answers. */

import type { LocalizedValue } from "./channels";

export type VirtualAgentActionKind = "ZelvoTool" | "McpTool" | "Connector" | "Script";
export type VirtualAgentApproval = "None" | "PersonConfirms" | "StaffApproves";

export interface VirtualAgentActionInput {
  key: string;
  label: LocalizedValue;
  required: boolean;
  maxLength: number;
}

export interface VirtualAgentAction {
  id: string;
  key: string;
  name: LocalizedValue;
  description: LocalizedValue;
  kind: VirtualAgentActionKind;
  tool: string | null;
  agentClientId: string | null;
  mcpServerId: string | null;
  connectorId: string | null;
  operation: string | null;
  scriptId: string | null;
  inputs: VirtualAgentActionInput[];
  roleKeys: string[];
  customerGroupIds: string[];
  signedInOnly: boolean;
  sensitive: boolean;
  approval: VirtualAgentApproval;
  active: boolean;
  /** Who may approve it in Approvals for automation: a Zelvo tool's own permission, else virtualagent.approve. */
  approverPermission: string;
  updatedAt: string;
}

export interface VirtualAgentActionChoices {
  agents: { clientId: string; name: string; tools: string[] }[];
  servers: { id: string; name: string; tools: string[] }[];
  connectors: { id: string; name: string; active: boolean; operations: { key: string; name: LocalizedValue }[] }[];
  scripts: { id: string; key: string; name: LocalizedValue; active: boolean }[];
  roles: { key: string; name: LocalizedValue }[];
  customerGroups: { id: string; name: LocalizedValue }[];
}

/** The keys an action's request takes for its kind (the others are left out). */
export function targetOf(kind: VirtualAgentActionKind, values: {
  tool: string; agentClientId: string; mcpServerId: string; connectorId: string; operation: string; scriptId: string;
}): Record<string, string | null> {
  switch (kind) {
    case "ZelvoTool":
      return { tool: values.tool || null, agentClientId: values.agentClientId || null };
    case "McpTool":
      return { tool: values.tool || null, mcpServerId: values.mcpServerId || null };
    case "Connector":
      return { connectorId: values.connectorId || null, operation: values.operation || null };
    default:
      return { scriptId: values.scriptId || null };
  }
}
