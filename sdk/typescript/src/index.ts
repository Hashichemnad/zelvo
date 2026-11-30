/**
 * The TypeScript and JavaScript SDK of Zelvo's REST API (module 28, task X2): the client generated
 * from the OpenAPI document with Kiota, behind Zelvo's own fetch: sign-in by API key or OAuth
 * client credentials (token refresh), the X-Zelvo-Tenant header, problem details as
 * {@link ZelvoApiError}, ETags and If-Match, paging, rate-limit back-off, Standard Webhooks
 * verification and a client for the MCP server's tools.
 */
import { AnonymousAuthenticationProvider, type RequestConfiguration } from "@microsoft/kiota-abstractions";
import {
  FetchRequestAdapter,
  HeadersInspectionHandler,
  HeadersInspectionOptions,
  HttpClient,
  ParametersNameDecodingHandler,
  UserAgentHandler,
} from "@microsoft/kiota-http-fetchlibrary";
import { createZelvoApiClient, type ZelvoApiClient } from "./generated/zelvoApiClient.js";

export type { ZelvoApiClient } from "./generated/zelvoApiClient.js";

/** OAuth 2.0 client credentials of an integration (Settings → Integrations → OAuth client). */
export interface ZelvoClientCredentials {
  /** The tenant realm's token endpoint, as Settings → Integrations shows it. */
  tokenUrl: string;
  clientId: string;
  clientSecret: string;
}

/** How to reach and sign in to a Zelvo installation. */
export interface ZelvoClientOptions {
  /** The installation's address, for example `https://servicedesk.example.ae`. */
  baseUrl: string;
  /** The tenant's slug (`X-Zelvo-Tenant`); leave out for the default tenant or its own host. */
  tenant?: string;
  /** An API key (`zvk_…`), sent as `X-Api-Key`. */
  apiKey?: string;
  /** OAuth client credentials, instead of an API key. */
  clientCredentials?: ZelvoClientCredentials;
  /** How often a request refused with 429 (or 503 with Retry-After) is sent again (default 3). */
  maxRetries?: number;
  /** The longest wait between retries in milliseconds (default 60 000). */
  maxRetryDelayMs?: number;
  /** Tests: the fetch to use (default `globalThis.fetch`). Redirects are never followed. */
  fetch?: typeof fetch;
}

/** A request the API refused, with its problem details (RFC 9457) and Zelvo's stable `code`. */
export class ZelvoApiError extends Error {
  constructor(
    readonly status: number,
    readonly code: string | null,
    readonly title: string | null,
    readonly detail: string | null,
    readonly errors: Record<string, string[]>,
    readonly body: string | null,
  ) {
    super(`${status} ${code ?? "error"}: ${title ?? detail ?? "The request was refused."}`);
    this.name = "ZelvoApiError";
  }

  /** 412: the record changed since its ETag was read. */
  get versionMismatch(): boolean {
    return this.status === 412;
  }

  /** The error of a refused answer. */
  static async fromResponse(response: Response): Promise<ZelvoApiError> {
    const text = (await response.text()).slice(0, 64 * 1024);
    let code: string | null = null;
    let title: string | null = null;
    let detail: string | null = null;
    const errors: Record<string, string[]> = {};
    try {
      const body = JSON.parse(text) as Record<string, unknown>;
      code = str(body.code) ?? str(body.error);
      title = str(body.title) ?? str(body.error_description);
      detail = str(body.detail);
      if (body.errors && typeof body.errors === "object" && !Array.isArray(body.errors)) {
        for (const [field, value] of Object.entries(body.errors as Record<string, unknown>)) {
          errors[field] = Array.isArray(value) ? value.map(String) : [String(value)];
        }
      }
    } catch {
      // Not JSON: the status is enough.
    }
    return new ZelvoApiError(response.status, code, title, detail, errors, text || null);
  }
}

const str = (value: unknown): string | null => (typeof value === "string" ? value : null);

/** How long to wait before sending again: Retry-After, else RateLimit-Reset, else 1, 2, 4 … seconds. */
export function retryDelayMs(response: Response, attempt: number, maxMs: number): number {
  const after = response.headers.get("retry-after");
  let wait: number | null = null;
  if (after !== null) {
    const seconds = Number(after);
    wait = Number.isFinite(seconds) ? seconds * 1000 : Date.parse(after) - Date.now();
  } else if (response.headers.get("ratelimit-reset") !== null) {
    wait = Number(response.headers.get("ratelimit-reset")) * 1000;
  }
  const ms = wait !== null && Number.isFinite(wait) ? wait : 2 ** attempt * 1000;
  return Math.min(Math.max(0, ms), maxMs);
}

/** Client-credentials tokens, fetched when needed and kept until a minute before they expire. */
class Tokens {
  private token: string | null = null;
  private expires = 0;
  private pending: Promise<string> | null = null;

  constructor(private readonly credentials: ZelvoClientCredentials, private readonly fetcher: typeof fetch) {}

  get(): Promise<string> {
    if (this.token && Date.now() < this.expires) return Promise.resolve(this.token);
    this.pending ??= this.fetchToken().finally(() => (this.pending = null));
    return this.pending;
  }

  invalidate(): void {
    this.token = null;
  }

  private async fetchToken(): Promise<string> {
    const response = await this.fetcher(this.credentials.tokenUrl, {
      method: "POST",
      headers: { "content-type": "application/x-www-form-urlencoded" },
      body: new URLSearchParams({ grant_type: "client_credentials", client_id: this.credentials.clientId, client_secret: this.credentials.clientSecret }),
      redirect: "manual",
    });
    if (!response.ok) throw await ZelvoApiError.fromResponse(response);
    const body = (await response.json()) as { access_token?: string; expires_in?: number };
    if (!body.access_token) throw new Error("The token endpoint sent no access token.");
    this.token = body.access_token;
    this.expires = Date.now() + Math.max(10, (body.expires_in ?? 300) - 60) * 1000;
    return this.token;
  }
}

/**
 * Zelvo's fetch: signs every request in, names the tenant, sends requests refused with 429 (or 503
 * with Retry-After) again, refreshes a client-credentials token once after a 401, and throws a
 * {@link ZelvoApiError} for every other refusal. Redirects are never followed (they would carry
 * the key to another host).
 */
export function createZelvoFetch(options: ZelvoClientOptions): typeof fetch {
  if (!options.apiKey && !options.clientCredentials) throw new Error("Give an API key or OAuth client credentials.");
  const base = options.fetch ?? globalThis.fetch.bind(globalThis);
  const tokens = options.clientCredentials ? new Tokens(options.clientCredentials, base) : null;
  const maxRetries = options.maxRetries ?? 3;
  const maxDelay = options.maxRetryDelayMs ?? 60_000;

  return async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    let refreshed = false;
    for (let attempt = 0; ; attempt++) {
      const headers = new Headers(init?.headers);
      headers.delete("x-api-key");
      headers.delete("authorization");
      if (options.apiKey) headers.set("X-Api-Key", options.apiKey);
      else if (tokens) headers.set("Authorization", `Bearer ${await tokens.get()}`);
      if (options.tenant && !headers.has("x-zelvo-tenant")) headers.set("X-Zelvo-Tenant", options.tenant);
      const response = await base(input, { ...init, headers, redirect: "manual" });
      if (response.status === 401 && tokens && !refreshed) {
        refreshed = true;
        tokens.invalidate();
        attempt--;
        continue;
      }
      const retryable = response.status === 429 || (response.status === 503 && response.headers.has("retry-after"));
      if (retryable && attempt < maxRetries) {
        const wait = retryDelayMs(response, attempt, maxDelay);
        await response.body?.cancel();
        await new Promise((resolve) => setTimeout(resolve, wait));
        continue;
      }
      if (!response.ok && response.status !== 304) throw await ZelvoApiError.fromResponse(response);
      return response;
    }
  };
}

/** The SDK's entry point. */
export interface ZelvoClient {
  /** The generated client: every operation of the REST API. */
  api: ZelvoApiClient;
  /** The REST API below `/api/v1`. */
  v1: ZelvoApiClient["api"]["v1"];
  /** The MCP server's tools (the integration must be made an AI agent). */
  mcp: ZelvoMcpClient;
}

/** A client for `options`. */
export function createZelvoClient(options: ZelvoClientOptions): ZelvoClient {
  const zelvoFetch = createZelvoFetch(options);
  // Kiota's handlers without its retry and redirect handlers: Zelvo's fetch retries, and never follows redirects.
  const http = new HttpClient(zelvoFetch, new ParametersNameDecodingHandler(), new UserAgentHandler(), new HeadersInspectionHandler());
  const adapter = new FetchRequestAdapter(new AnonymousAuthenticationProvider(), undefined, undefined, http);
  let baseUrl = options.baseUrl;
  while (baseUrl.endsWith("/")) baseUrl = baseUrl.slice(0, -1);
  adapter.baseUrl = baseUrl;
  const api = createZelvoApiClient(adapter);
  return { api, v1: api.api.v1, mcp: new ZelvoMcpClient(zelvoFetch, `${baseUrl}/api/v1/mcp`) };
}

/**
 * A record's ETag, to send back as If-Match with a change (412 `version-mismatch` when someone else changed it first).
 *
 * ```ts
 * const etag = new ZelvoETag();
 * const incident = await zelvo.v1.incidents.byId(id).get(etag.capture());
 * await zelvo.v1.incidents.byId(id).patch({ title: "New" }, etag.ifMatch());
 * ```
 */
export class ZelvoETag {
  private readonly inspection = new HeadersInspectionOptions({ inspectResponseHeaders: true });

  /** The ETag of the last answer read with {@link capture}. */
  get value(): string | null {
    return this.inspection.getResponseHeaders().get("etag")?.values().next().value ?? null;
  }

  /** Request configuration that keeps the answer's ETag. */
  capture<T extends object>(configuration: RequestConfiguration<T> = {}): RequestConfiguration<T> {
    return { ...configuration, options: [...(configuration.options ?? []), this.inspection] };
  }

  /** Request configuration that sends If-Match with the ETag read. */
  ifMatch<T extends object>(configuration: RequestConfiguration<T> = {}): RequestConfiguration<T> {
    return ifMatch(this.value, configuration);
  }
}

/** Request configuration that sends If-Match with `etag`. */
export function ifMatch<T extends object>(etag: string | null | undefined, configuration: RequestConfiguration<T> = {}): RequestConfiguration<T> {
  return etag ? { ...configuration, headers: { ...(configuration.headers ?? {}), "If-Match": etag } } : configuration;
}

/** Largest page the API gives. */
export const maxPageSize = 100;

/**
 * Every item of a paged list (`page` from 1, `pageSize` at most 100; answers `{ items, page, pageSize, totalCount }`).
 *
 * ```ts
 * for await (const incident of allPages((page, pageSize) => zelvo.v1.incidents.get({ queryParameters: { page, pageSize } }))) { … }
 * ```
 */
export async function* allPages<T>(
  fetchPage: (page: number, pageSize: number) => Promise<{ items?: T[] | null; totalCount?: number | null } | undefined>,
  pageSize = maxPageSize,
): AsyncGenerator<T> {
  const size = Math.min(Math.max(1, pageSize), maxPageSize);
  let seen = 0;
  for (let page = 1; ; page++) {
    const result = await fetchPage(page, size);
    const items = result?.items ?? [];
    for (const item of items) yield item;
    seen += items.length;
    if (!result || items.length < size || (typeof result.totalCount === "number" && seen >= result.totalCount)) return;
  }
}

const textEncoder = new TextEncoder();

function base64ToBytes(value: string): Uint8Array | null {
  try {
    const binary = atob(value);
    return Uint8Array.from(binary, (c) => c.charCodeAt(0));
  } catch {
    return null;
  }
}

/**
 * Checks one of Zelvo's outgoing webhooks (Standard Webhooks): `webhook-id`, `webhook-timestamp` and
 * `webhook-signature` (`v1,` + base64 HMAC-SHA256 over `{id}.{timestamp}.{body}` keyed with the bytes of
 * the `whsec_` secret; several during a rotation), within five minutes. Works in Node.js 20+ and browsers.
 */
export async function verifyWebhook(
  secret: string,
  headers: { id: string | null | undefined; timestamp: string | null | undefined; signature: string | null | undefined },
  body: string,
  { toleranceSeconds = 300, now = Date.now() }: { toleranceSeconds?: number; now?: number } = {},
): Promise<boolean> {
  const { id, timestamp, signature } = headers;
  if (!id || !timestamp || !signature || !/^\d+$/.test(timestamp) || !secret.startsWith("whsec_")) return false;
  if (Math.abs(now / 1000 - Number(timestamp)) > toleranceSeconds) return false;
  const keyBytes = base64ToBytes(secret.slice(6));
  if (!keyBytes) return false;
  const key = await crypto.subtle.importKey("raw", keyBytes as BufferSource, { name: "HMAC", hash: "SHA-256" }, false, ["verify"]);
  const content = textEncoder.encode(`${id}.${timestamp}.${body}`);
  for (const candidate of signature.split(" ")) {
    if (!candidate.startsWith("v1,")) continue;
    const given = base64ToBytes(candidate.slice(3));
    // crypto.subtle.verify compares in constant time.
    if (given && (await crypto.subtle.verify("HMAC", key, given as BufferSource, content))) return true;
  }
  return false;
}

/** The webhook headers of a request (`Headers`, a Node.js `IncomingHttpHeaders` or a plain object). */
export function webhookHeaders(headers: Headers | Record<string, string | string[] | undefined>) {
  const get = (name: string) => {
    if (headers instanceof Headers) return headers.get(name);
    const value = headers[name] ?? headers[name.toLowerCase()];
    return Array.isArray(value) ? value[0] : (value ?? null);
  };
  return { id: get("webhook-id"), timestamp: get("webhook-timestamp"), signature: get("webhook-signature") };
}

/**
 * A small client of Zelvo's MCP server (`/api/v1/mcp`, Streamable HTTP, stateless): the tools the
 * integration's AI agent may use, and calling one (changes wait for a person's approval unless turned off).
 */
export class ZelvoMcpClient {
  private id = 0;

  constructor(private readonly zelvoFetch: typeof fetch, private readonly endpoint: string) {}

  /** The tools offered: `{ name, description, inputSchema }` each. */
  async listTools(): Promise<Array<{ name: string; description?: string; inputSchema?: unknown }>> {
    const result = await this.call("tools/list", {});
    return (result.tools as Array<{ name: string }>) ?? [];
  }

  /** Calls a tool; the result's `content` and `isError` as the server sent them. */
  callTool(name: string, args: Record<string, unknown> = {}): Promise<Record<string, unknown>> {
    return this.call("tools/call", { name, arguments: args });
  }

  private async call(method: string, params: Record<string, unknown>): Promise<Record<string, unknown>> {
    const response = await this.zelvoFetch(this.endpoint, {
      method: "POST",
      headers: { "content-type": "application/json", accept: "application/json, text/event-stream" },
      body: JSON.stringify({ jsonrpc: "2.0", id: ++this.id, method, params }),
    });
    const answer = parseMcp(await response.text(), response.headers.get("content-type"));
    if (answer?.error) {
      const error = answer.error as { message?: string };
      throw new ZelvoApiError(response.status, "mcp-error", error.message ?? null, JSON.stringify(error), {}, null);
    }
    return (answer?.result as Record<string, unknown>) ?? {};
  }
}

/** A JSON-RPC answer from JSON or Server-Sent Events (the last `data:` message with an id). */
export function parseMcp(text: string, contentType: string | null): Record<string, unknown> | null {
  const parse = (value: string) => {
    try {
      const parsed: unknown = JSON.parse(value);
      return parsed && typeof parsed === "object" ? (parsed as Record<string, unknown>) : null;
    } catch {
      return null;
    }
  };
  if (contentType?.startsWith("text/event-stream")) {
    let last: Record<string, unknown> | null = null;
    for (const line of text.split("\n")) {
      if (line.startsWith("data:")) {
        const data = parse(line.slice(5).trim());
        if (data && "id" in data) last = data;
      }
    }
    return last;
  }
  return parse(text);
}
