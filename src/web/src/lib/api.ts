import "server-only";
import { revalidateTag } from "next/cache";
import { cookies, headers as requestHeaders } from "next/headers";
import { cache } from "react";
import { getRequestAuthConfig } from "./auth/config";
import { getSession } from "./auth/session";
import { clientAddress, trustedProxyHops } from "./client-address";
import { clientCookieName, withClient, type ServedClient } from "./clients";
import { clientOfSession } from "./person-client";
import type { ApiCalendar, ApiDigits } from "./format";

/**
 * Server-side client for the Zelvo API. The web app uses the same public API as integrations.
 */

export type HealthStatus = "Healthy" | "Degraded" | "Unhealthy";

export interface HealthReport {
  status: HealthStatus;
  checks: { name: string; status: HealthStatus }[];
}

export interface SystemInfo {
  product: string;
  version: string;
  languages: string[];
  licenseMode: string;
  /** production, test (the test installation every license includes), demo or development. */
  environment?: string;
  /** Task F3: a valid license applies. */
  activated?: boolean;
  /** Task F3: the installation waits for a license for its servers; only the activation screens work. */
  activationRequired?: boolean;
  /** Task F3: licensed modules (m01-incidents and so on). */
  modules?: string[];
}

const apiBaseUrl = process.env.API_INTERNAL_URL ?? "http://localhost:8080";
const timeoutMs = 3000;
const proxyHops = trustedProxyHops(process.env.TRUSTED_PROXY_HOPS);

/** `X-Forwarded-For` with the browser's address, for the API's rate limits and audit log; empty outside a request. */
async function forwardedFor(): Promise<Record<string, string>> {
  try {
    const address = clientAddress((await requestHeaders()).get("x-forwarded-for"), proxyHops);
    return address ? { "X-Forwarded-For": address } : {};
  } catch {
    return {};
  }
}

/** Task T1: the client chosen in the switcher (a cookie of this browser session), or null. */
export async function chosenClient(): Promise<string | null> {
  try {
    return (await cookies()).get(clientCookieName)?.value ?? null;
  } catch {
    return null;
  }
}

/** Task T2: the client whose portal the request's host is, or null (also outside a request). */
async function hostClient(): Promise<string | null> {
  try {
    return (await getRequestAuthConfig()).client;
  } catch {
    return null;
  }
}

/**
 * Task T2: whose look and public pages the browser gets: the client of the host, else the client
 * the signed-in person belongs to, else the organisation's own (null).
 */
const portalClient = cache(async (): Promise<string | null> => {
  const host = await hostClient();
  if (host) return host;
  try {
    const config = await getRequestAuthConfig();
    const session = await getSession(config);
    if (!session) return null;
    return await clientOfSession(session.id, async () => {
      const user = await getCurrentUser(session.data.accessToken, config.tenant);
      return user ? user.clientId ?? null : undefined;
    });
  } catch {
    return null;
  }
});

/** The header that tells the API which client's portal a visitor is on. */
const forClient = (client: string | null): Record<string, string> => (client ? { "X-Zelvo-Client": client } : {});

/** Image addresses that also say whose image it is, because the browser fetches them without a page around them. */
function ofClient<T extends Record<string, string | null> | null>(images: T, client: string | null): T {
  if (!client || !images) return images;
  return Object.fromEntries(Object.entries(images).map(([name, url]) => [name, url && `${url}${url.includes("?") ? "&" : "?"}client=${client}`])) as T;
}

async function getJson<T>(path: string): Promise<T | null> {
  try {
    const response = await fetch(new URL(path, apiBaseUrl), {
      cache: "no-store",
      signal: AbortSignal.timeout(timeoutMs),
      headers: { Accept: "application/json", ...(await forwardedFor()) },
    });
    // Readiness answers 503 with a body when a dependency is down; that body is still useful.
    if (!response.ok && response.status !== 503) {
      return null;
    }
    return (await response.json()) as T;
  } catch {
    return null;
  }
}

export function getHealth(): Promise<HealthReport | null> {
  return getJson<HealthReport>("/health/ready");
}

/** Task F4: the update users are told about (open to everyone). */
export function getMaintenance(): Promise<import("./updates").Maintenance | null> {
  return getJson("/api/v1/system/maintenance");
}

export function getSystemInfo(): Promise<SystemInfo | null> {
  return getJson<SystemInfo>("/api/v1/system/info");
}

/** Bilingual text as the API returns it. */
export interface LocalizedText {
  en: string | null;
  ar: string | null;
  missing: string[];
}

/** Language, calendar and digits for display. */
export interface DisplaySettings {
  language: "en" | "ar";
  calendar: ApiCalendar;
  digits: ApiDigits;
}

/** A user's own choices (null: the tenant default) and what applies (GET /api/v1/me/preferences). */
export interface Preferences {
  language: "en" | "ar" | null;
  calendar: ApiCalendar | null;
  digits: ApiDigits | null;
  effective: DisplaySettings;
  /** Own theme (UI-3), or null for the tenant's. */
  theme?: import("./themes").ThemeKey | null;
  /** Own light or dark mode, or null to follow the device. */
  colourScheme?: import("./themes").ColourScheme | null;
}

/** The tenant's language and region defaults (GET /api/v1/settings/localization). */
export interface LocalizationSettings {
  defaultLanguage: "en" | "ar";
  defaultCalendar: ApiCalendar;
  defaultDigits: ApiDigits;
  updatedAt: string | null;
}

/** The signed-in user (GET /api/v1/me). */
/** Settings → Search: the tenant's search index (GET /api/v1/search/status). */
export interface SearchStatus {
  available: boolean;
  documents: number | null;
  pendingUpdates: number;
  failedUpdates: number;
  lastError: string | null;
  lastErrorAt: string | null;
  lastIndexedAt: string | null;
  schemaVersion: number | null;
  currentSchemaVersion: number;
  rebuildRequestedAt: string | null;
  rebuildCompletedAt: string | null;
  rebuildInProgress: boolean;
}

export interface CurrentUser {
  id: string;
  email: string | null;
  displayName: string | null;
  roles: { key: string; name: LocalizedText; requiresMfa: boolean }[];
  permissions: string[];
  pendingPermissions: string[];
  mfa: { satisfied: boolean; required: boolean };
  preferences: Preferences;
  /** Whether round-robin may give this user tickets (task B2). */
  availableForAssignment?: boolean;
  /** Assignment groups the user belongs to (task B2). */
  groups?: { id: string; name: LocalizedText; isLead: boolean }[];
  /** Task T1: the client the person belongs to, in an organisation that serves clients. */
  clientId?: string | null;
  /** Task T1: staff only: the active clients they serve; null when the organisation has none. */
  clients?: ServedClient[] | null;
}

/**
 * Calls the API as the signed-in user, for the session's tenant. An empty access token calls it
 * as a visitor (only endpoints open to visitors answer).
 */
export async function apiFetch(path: string, accessToken: string, tenant: string, init: RequestInit = {}): Promise<Response> {
  const headers = new Headers(init.headers);
  if (accessToken) {
    headers.set("Authorization", `Bearer ${accessToken}`);
  }
  headers.set("X-Zelvo-Tenant", tenant);
  const portal = await hostClient();
  if (portal && !headers.has("X-Zelvo-Client")) {
    headers.set("X-Zelvo-Client", portal);
  }
  if (!headers.has("Accept")) {
    headers.set("Accept", "application/json");
  }
  for (const [name, value] of Object.entries(await forwardedFor())) {
    headers.set(name, value);
  }
  // Task T1: lists and new records follow the client switcher; the API decides what may be seen.
  const target = accessToken ? withClient(path, init.method ?? "GET", await chosenClient()) : path;
  return fetch(new URL(target, apiBaseUrl), {
    ...init,
    headers,
    cache: "no-store",
    signal: init.signal ?? AbortSignal.timeout(10_000),
  });
}

/** The signed-in user; one API call per request however many components ask. */
export const getCurrentUser = cache(async (accessToken: string, tenant: string): Promise<CurrentUser | null> => {
  try {
    const response = await apiFetch("/api/v1/me", accessToken, tenant);
    return response.ok ? ((await response.json()) as CurrentUser) : null;
  } catch {
    return null;
  }
});

/** Calls the API as the signed-in user and returns the JSON body, or null on any failure. */
export async function getJsonAs<T>(path: string, accessToken: string, tenant: string): Promise<T | null> {
  try {
    const response = await apiFetch(path, accessToken, tenant);
    return response.ok ? ((await response.json()) as T) : null;
  } catch {
    return null;
  }
}

/** Cache tag of a tenant's language and region defaults in Next's data cache. */
export function localizationSettingsTag(tenant: string): string {
  return `zelvo-localization-${tenant}`;
}

/**
 * The tenant's language and region defaults, readable without signing in. Pages keep them in
 * Next's data cache for a minute, shared by all of the app's bundles, so visitors' pages do not
 * call the API each time; saving them in Settings expires the cache at once
 * (`forgetLocalizationSettings`). `useCache: false` always asks the API.
 */
export async function getLocalizationSettings(
  tenant: string,
  { useCache = true }: { useCache?: boolean } = {},
): Promise<LocalizationSettings | null> {
  try {
    const response = await fetch(new URL("/api/v1/settings/localization", apiBaseUrl), {
      ...(useCache ? { next: { revalidate: 60, tags: [localizationSettingsTag(tenant)] } } : { cache: "no-store" as const }),
      signal: AbortSignal.timeout(timeoutMs),
      headers: { Accept: "application/json", "X-Zelvo-Tenant": tenant },
    });
    return response.ok ? ((await response.json()) as LocalizationSettings) : null;
  } catch {
    return null;
  }
}

/** Expires the cached defaults, after an admin changes them through this web app. */
export function forgetLocalizationSettings(tenant: string): void {
  revalidateTag(localizationSettingsTag(tenant), { expire: 0 });
}

/** Cache tag of a tenant's published branding (task F1). */
export function brandingTag(tenant: string): string {
  return `zelvo-branding-${tenant}`;
}

/** The tenant's published branding, cached for a minute like the language defaults; null when the API cannot be reached. */
export async function getBranding(tenant: string): Promise<import("./branding").PublicBranding | null> {
  try {
    const client = await portalClient();
    const response = await fetch(new URL("/api/v1/branding", apiBaseUrl), {
      next: { revalidate: 60, tags: [brandingTag(tenant)] },
      signal: AbortSignal.timeout(timeoutMs),
      headers: { Accept: "application/json", "X-Zelvo-Tenant": tenant, ...forClient(client) },
    });
    if (!response.ok) return null;
    const branding = (await response.json()) as import("./branding").PublicBranding;
    return { ...branding, images: ofClient(branding.images, client) };
  } catch {
    return null;
  }
}

/** Cache tag of the installable app's settings (task J1). */
export function appInfoTag(tenant: string): string {
  return `app:${tenant}`;
}

/** Task J1: whether the installed app may keep data offline and the tenant's app icon sizes (cached for a minute). */
export async function getAppInfo(tenant: string): Promise<import("./pwa/manifest").AppInfo | null> {
  try {
    const client = await portalClient();
    const response = await fetch(new URL("/api/v1/app", apiBaseUrl), {
      next: { revalidate: 60, tags: [appInfoTag(tenant), brandingTag(tenant)] },
      signal: AbortSignal.timeout(timeoutMs),
      headers: { Accept: "application/json", "X-Zelvo-Tenant": tenant, ...forClient(client) },
    });
    if (!response.ok) return null;
    const app = (await response.json()) as import("./pwa/manifest").AppInfo;
    return { ...app, icons: ofClient(app.icons, client) };
  } catch {
    return null;
  }
}

/** Expires the cached app settings after an administrator changes them through this web app. */
export function forgetAppInfo(tenant: string): void {
  revalidateTag(appInfoTag(tenant), { expire: 0 });
}

/** Expires the cached branding after an administrator publishes or discards through this web app. */
export function forgetBranding(tenant: string): void {
  revalidateTag(brandingTag(tenant), { expire: 0 });
}

/** Sign-in methods besides password and email code (GET /api/v1/identity/sign-in-methods). */
export interface SignInMethods {
  uaePass: { enabled: boolean; signOutUrl: string | null };
  /** Task T2: the identity provider of the client whose portal this is, or null. */
  directory?: string | null;
}

/** The tenant's sign-in methods, readable without signing in; null when the API cannot be reached. */
export async function getSignInMethods(tenant: string): Promise<SignInMethods | null> {
  try {
    const response = await fetch(new URL("/api/v1/identity/sign-in-methods", apiBaseUrl), {
      cache: "no-store",
      signal: AbortSignal.timeout(timeoutMs),
      headers: { Accept: "application/json", "X-Zelvo-Tenant": tenant, ...forClient(await hostClient()), ...(await forwardedFor()) },
    });
    return response.ok ? ((await response.json()) as SignInMethods) : null;
  } catch {
    return null;
  }
}

/** Why the API refused this sign-in (its problem code, for example "uae-pass-level-too-low"), or null. */
export async function getSignInRefusal(accessToken: string, tenant: string): Promise<string | null> {
  try {
    const response = await apiFetch("/api/v1/me", accessToken, tenant);
    if (response.status !== 403) {
      return null;
    }
    const problem = (await response.json().catch(() => null)) as { code?: unknown } | null;
    return typeof problem?.code === "string" ? problem.code : null;
  } catch {
    return null;
  }
}

/** A sample organisation of a demo installation. */
export interface DemoOrganisation {
  slug: string;
  kind: "Government" | "Company" | "ServiceProvider";
  name: LocalizedText;
}

/** A ready-made demo user: one per persona. */
export interface DemoUser {
  persona: string;
  roleKey: string;
  roleName: LocalizedText;
  displayName: string;
  username: string;
  /** The client they belong to (task T2). */
  client?: LocalizedText | null;
}

/** Demo mode for the request's sample organisation (GET /api/v1/demo). */
export interface DemoInfo {
  organisation: string;
  organisations: DemoOrganisation[];
  users: DemoUser[];
  lastResetAt: string | null;
}

/** Demo mode of `tenant`; null when this is not a demo installation (or the API cannot be reached). */
export async function getDemo(tenant: string): Promise<DemoInfo | null> {
  try {
    const response = await fetch(new URL("/api/v1/demo", apiBaseUrl), {
      cache: "no-store",
      signal: AbortSignal.timeout(timeoutMs),
      headers: { Accept: "application/json", "X-Zelvo-Tenant": tenant },
    });
    return response.ok ? ((await response.json()) as DemoInfo) : null;
  } catch {
    return null;
  }
}

/**
 * Websites that may frame a chat widget (task E2), for the widget page's frame-ancestors policy;
 * cached for a minute. None when the widget is unknown or the API cannot be reached.
 */
export async function getWidgetOrigins(tenant: string, widgetId: string): Promise<string[]> {
  try {
    const response = await fetch(new URL(`/api/v1/chat/widgets/${encodeURIComponent(widgetId)}/public`, apiBaseUrl), {
      next: { revalidate: 60 },
      signal: AbortSignal.timeout(timeoutMs),
      headers: { Accept: "application/json", "X-Zelvo-Tenant": tenant },
    });
    if (!response.ok) return [];
    const widget = (await response.json()) as { allowedOrigins?: unknown };
    return Array.isArray(widget.allowedOrigins)
      ? widget.allowedOrigins.filter((o): o is string => typeof o === "string" && /^https?:\/\/[a-z0-9.:-]+$/i.test(o))
      : [];
  } catch {
    return [];
  }
}

/** Cache tag of a tenant's published privacy notice (task F5). */
export function privacyNoticeTag(tenant: string): string {
  return `zelvo-privacy-notice-${tenant}`;
}

/**
 * Task F5: the tenant's published privacy notice, open to visitors and cached for a minute like
 * the branding; null when there is none or the API cannot be reached.
 */
export async function getPublishedPrivacyNotice(tenant: string): Promise<import("./privacy").PrivacyNotice | null> {
  try {
    const response = await fetch(new URL("/api/v1/privacy/notice", apiBaseUrl), {
      next: { revalidate: 60, tags: [privacyNoticeTag(tenant)] },
      signal: AbortSignal.timeout(timeoutMs),
      headers: { Accept: "application/json", "X-Zelvo-Tenant": tenant, ...forClient(await portalClient()) },
    });
    return response.ok ? ((await response.json()) as import("./privacy").PrivacyNotice) : null;
  } catch {
    return null;
  }
}

/** Expires the cached notice after an administrator publishes a new version through this web app. */
export function forgetPrivacyNotice(tenant: string): void {
  revalidateTag(privacyNoticeTag(tenant), { expire: 0 });
}
