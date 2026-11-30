// TypeScript definitions of Zelvo's script host object (module 28, task X1).
// Scripts are JavaScript (ECMAScript 2023, strict mode, no modules): define `function run(input)`
// and return an object (its keys are the script's outputs). There is no eval, new Function,
// setTimeout, require, import, file system or network other than zelvo.http.

/** The answer of zelvo.api. */
interface ZelvoApiResponse<T = any> {
  /** HTTP status, for example 200, 201, 404, 412. */
  status: number;
  /** status is 2xx. */
  ok: boolean;
  /** The ETag to send back as ifMatch with a change. */
  etag: string | null;
  /** Location of something created. */
  location: string | null;
  /** The JSON body (problem details with a code when ok is false), or text. */
  body: T;
}

interface ZelvoApiOptions {
  /** If-Match: the ETag of what you change, so another change is not overwritten (412 otherwise). */
  ifMatch?: string;
}

/** Zelvo's REST API as the script's own identity (its role narrowed by its scopes). */
interface ZelvoApi {
  /** For example zelvo.api.get('/incidents/' + input.ticket.id). Paths are below /api/v1. */
  get<T = any>(path: string, options?: ZelvoApiOptions): ZelvoApiResponse<T>;
  post<T = any>(path: string, body?: unknown, options?: ZelvoApiOptions): ZelvoApiResponse<T>;
  put<T = any>(path: string, body?: unknown, options?: ZelvoApiOptions): ZelvoApiResponse<T>;
  patch<T = any>(path: string, body?: unknown, options?: ZelvoApiOptions): ZelvoApiResponse<T>;
  delete<T = any>(path: string, options?: ZelvoApiOptions): ZelvoApiResponse<T>;
}

interface ZelvoHttpRequest {
  method?: "GET" | "HEAD" | "POST" | "PUT" | "PATCH" | "DELETE";
  /** HTTPS address on one of the script's approved hosts. */
  url: string;
  headers?: Record<string, string>;
  /** Objects are sent as JSON. */
  body?: unknown;
}

interface ZelvoHttpResponse {
  status: number;
  ok: boolean;
  /** content-type, location, etag, last-modified, retry-after, x-request-id when present. */
  headers: Record<string, string>;
  /** The body as text (JSON.parse it when it is JSON). At most 1 MB. */
  body: string;
}

/** Outgoing HTTP to the script's approved hosts only, through Zelvo's outgoing-request policy. Test runs allow GET and HEAD only. */
interface ZelvoHttp {
  request(request: ZelvoHttpRequest): ZelvoHttpResponse;
  get(url: string, headers?: Record<string, string>): ZelvoHttpResponse;
  post(url: string, body?: unknown, headers?: Record<string, string>): ZelvoHttpResponse;
  put(url: string, body?: unknown, headers?: Record<string, string>): ZelvoHttpResponse;
  patch(url: string, body?: unknown, headers?: Record<string, string>): ZelvoHttpResponse;
  delete(url: string, headers?: Record<string, string>): ZelvoHttpResponse;
}

interface ZelvoSecrets {
  /** The value of the script's secret `name` (set in Settings → Scripts), or null. */
  get(name: string): string | null;
}

interface ZelvoLog {
  /** Up to 200 entries a run, 2,000 characters each; personal data is masked when stored. */
  info(...parts: unknown[]): void;
  warn(...parts: unknown[]): void;
  error(...parts: unknown[]): void;
}

interface ZelvoRun {
  id: string;
  /** A test run: the API refuses every change. */
  dryRun: boolean;
  trigger: "Test" | "Manual" | "Workflow" | "Schedule" | "Action";
}

/** A refused host call throws an Error with a code, for example host-not-approved, script-dry-run. */
interface ZelvoError extends Error {
  code: string;
}

interface Zelvo {
  api: ZelvoApi;
  http: ZelvoHttp;
  secrets: ZelvoSecrets;
  log: ZelvoLog;
  run: ZelvoRun;
}

declare const zelvo: Zelvo;

/** console.* writes to zelvo.log. */
declare const console: Pick<Console, "log" | "info" | "warn" | "error">;

/**
 * Workflow runs get `input.ticket` ({ id, number, type }) and the inputs the rule fills in.
 * Return an object whose keys are the outputs; they can become an internal note and answers on the ticket's form.
 */
declare function run(input: { ticket?: { id: string; number: string; type: string }; [key: string]: unknown }): Record<string, unknown> | void;
