import type { LocalizedText } from "./api";

/**
 * Multi-client (MSP) mode (module 30, task T1). An organisation that serves clients keeps each
 * client's records apart in its database; the web app only says which client the person is
 * working for: the client switcher (a cookie of this browser session) or a list's own client
 * filter, sent to the API as `?client=`. The API and the database decide what may be seen.
 */

/** A client the signed-in member of staff serves (GET /api/v1/me). */
export interface ServedClient {
  id: string;
  key: string;
  name: LocalizedText;
}

/** GET /api/v1/clients. */
export interface Client extends ServedClient {
  active: boolean;
  emailDomains: string[];
  createdAt: string;
}

/** GET /api/v1/clients/{id}. */
export interface ClientDetail {
  client: Client;
  people: number;
  openTickets: number;
  users: { id: string; displayName: string | null }[];
  groups: { id: string; name: LocalizedText }[];
}

/** GET /api/v1/settings/client-mode. */
export interface ClientMode {
  enabled: boolean;
  clients: number;
  activeClients: number;
  maxClients: number;
}

/** GET /api/v1/client-assignments/{kind}. */
export interface ClientAssignment {
  id: string;
  clientId: string | null;
  offeredTo: string[] | null;
  access: "Own" | "Listed" | "All" | null;
  clientIds: string[] | null;
}

/** The kinds of the client-assignments endpoint and the permission to give one to a client (null: never changed by hand). */
export const clientKinds = {
  ticket: null, "alert-group": null, chat: null, "problem-suggestion": null, "voice-theme": null, improvement: null, "ai-action": null,
  "maintenance-window": null, "change-blackout": null, "report-schedule": null, "status-incident": null,
  user: "users.manage", integration: "integrations.manage", webhook: "integrations.manage", mailbox: "channels.manage", "messaging-channel": "channels.manage",
  "chat-widget": "channels.manage", connector: "connectors.manage", "monitoring-source": "connectors.manage", "discovery-source": "cmdb.discovery.manage",
  domain: "branding.manage", "configuration-item": "cmdb.manage", "asset-contract": "assets.manage", "software-license": "assets.manage", "business-calendar": "sla.manage",
  "customer-group": "sla.manage", "sla-policy": "sla.manage", department: "directory.manage", location: "directory.manage", "form-binding": "forms.manage",
  catalog: "catalog.manage", service: "catalog.manage", article: "knowledge.publish", "status-component": "statuspage.manage",
} as const satisfies Record<string, string | null>;
export type ClientKind = keyof typeof clientKinds;

/** Kinds the organisation offers to clients while keeping them its own. */
export const offeredKinds: readonly ClientKind[] = ["catalog", "service", "article"];
/** Kinds that name the clients whose records they work with. */
export const accessKinds: readonly ClientKind[] = ["integration", "webhook"];

/** Task T2: settings a client may have of its own: `?client=` on their addresses, or nothing for the organisation's. */
export function ofClient(client: string | null | undefined): string {
  return client ? `?client=${encodeURIComponent(client)}` : "";
}

/** GET /api/v1/setup/templates, as far as the choice for a client needs. */
export interface ClientTemplate {
  key: string;
  name: LocalizedText;
}

/** POST /api/v1/clients/{id}/administrators. */
export interface ClientAdministrator {
  userId: string;
  email: string;
  token: string;
  host: string | null;
  expiresAt: string;
}

/** The switcher's cookie: a client's id, `own`, or absent for every client. It ends with the browser session. */
export const clientCookieName = "zelvo-client";
/** The organisation's own records. */
export const ownClient = "own";
/** Every client, in a list's own filter (it overrides the switcher). */
export const allClients = "all";

const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const anyGuid = /[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/i;

export function isClientChoice(value: string | null | undefined): value is string {
  return !!value && (value === ownClient || guid.test(value));
}

/** The person's own things, public pages and settings of the whole organisation are the same whichever client is chosen. */
const always = /^\/api\/v1\/(me|clients|client-assignments|settings|public|portal|chat|app|apps|live|system|identity|branding|privacy|demo|setup|updates|license|catalog\/published|cobrowse|groups|incidents\/bulk)(\/|$|\?)/;

/**
 * The address with the chosen client on it: lists (reads) show that client's records, new records
 * (POST) are made for it. Addresses that name a record are left alone, so a link to another
 * client's record still opens. A list's own `client` filter wins over the switcher.
 */
export function withClient(path: string, method: string, choice: string | null | undefined): string {
  const at = path.indexOf("?");
  const pathname = at < 0 ? path : path.slice(0, at);
  const query = new URLSearchParams(at < 0 ? "" : path.slice(at + 1));
  const own = query.get("client");
  if (own === allClients || own === "") {
    query.delete("client");
    return query.size > 0 ? `${pathname}?${query}` : pathname;
  }
  if (own || !isClientChoice(choice) || !["GET", "POST"].includes(method.toUpperCase()) || always.test(path) || anyGuid.test(pathname)) return path;
  query.set("client", choice);
  return `${pathname}?${query}`;
}

/** A client's name in the page's language, else in the other one. */
export function clientName(client: Pick<ServedClient, "name" | "key">, locale: string): string {
  return (locale === "ar" ? client.name.ar ?? client.name.en : client.name.en ?? client.name.ar) ?? client.key;
}
