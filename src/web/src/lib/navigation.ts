/**
 * The side navigation's model (UI-1, UI redesign task U1): areas, their entries, and who sees
 * each entry. The same rules the top menu had (permissions, licensed modules, apps with entries)
 * decide; nothing here grants access, the pages and the API still check it.
 */

import { hasRecordPermission } from "./records";
import { isKnowledgeStaff } from "./knowledge";
import { canDecideAiActions } from "./mcp";
import { canSeeReports, seesDashboards } from "./reports";
import { moduleShown, modules } from "./license";
import { sectionsByCategory, type SettingsCategory, type SettingsSection } from "./settings-sections";

/** Icons the shell knows (Lucide names, mapped in components/shell/icons.tsx). */
export type NavIcon =
  | "home" | "catalog" | "report" | "tickets" | "contact" | "approvals" | "workspace" | "incidents" | "chats" | "cobrowse" | "voice" | "records" | "apps"
  | "tasks" | "aiApprovals" | "requests" | "payments" | "help" | "knowledge" | "knownErrors" | "problems" | "changes" | "reviews"
  | "events" | "runbooks" | "statusPage" | "cmdb" | "assets" | "reports" | "evidence" | "improvement" | "wellbeing" | "settings" | "privacy"
  // Task U4: the admin home and the categories of Settings.
  | "clients" | "time" | "adminHome" | "organisation" | "peopleAccess" | "serviceDesk" | "catalogForms" | "channels" | "operations" | "experience" | "platform" | "installation";

export type NavGroupKey =
  | "home" | "selfService" | "serviceDesk" | "requests" | "knowledge" | "problemsChanges" | "operations" | "cmdbAssets" | "reports" | "administration";

export interface NavEntry {
  /** Unique key, also the label's translation key under `shell.nav`. */
  key: string;
  /** Path below the locale (`/workspace`). */
  href: string;
  icon: NavIcon;
  /** The visible label (already translated by the server). */
  label: string;
  /** Kept from the old header for the e2e tests. */
  testId?: string;
  /** Other paths that belong to this entry (My tickets: My requests, My incidents, ...). */
  also?: string[];
  /** Task U4: entries below this one (the sections of a Settings category); this entry is then a disclosure, not a link. */
  children?: NavEntry[];
  /** Task U4: more words the command palette matches (a section's description, its name in the other language). */
  keywords?: string[];
}

/** Task U4: the Settings sections a person may open, grouped and already translated (see settingsNavigation). */
export interface SettingsNavCategory {
  key: string;
  label: string;
  icon: NavIcon;
  entries: NavEntry[];
}

export interface NavGroup {
  key: NavGroupKey;
  label: string;
  entries: NavEntry[];
}

export interface NavContext {
  /** The signed-in person's permissions, or null for visitors. */
  permissions: string[] | null;
  /** Licensed modules (undefined: unknown, everything shown). */
  licensed: readonly string[] | undefined;
  /** Active apps the person may use (task K3). */
  appCount: number;
  /** Whether the person may open at least one Settings section. */
  settings: boolean;
  /** Task U4: the Settings categories shown in the Administration area. */
  settingsCategories?: SettingsNavCategory[];
  /** Task T1: staff of an organisation that serves clients. */
  servesClients?: boolean;
  /** Task T2: the client the person belongs to. */
  clientId?: string | null;
}

/** Task U4: who gets the admin home (tenant and installation administrators). */
export function isAdministrator(permissions: readonly string[] | null): boolean {
  return !!permissions && ["settings.manage", "setup.manage", "installation.manage"].some((p) => permissions.includes(p));
}

interface EntryRule {
  key: string;
  group: NavGroupKey;
  href: string;
  icon: NavIcon;
  testId?: string;
  also?: string[];
  /** Who sees it. */
  shown: (c: Required<Pick<NavContext, "appCount" | "settings">> & { p: string[] | null; has: (permission: string) => boolean; licensed: NavContext["licensed"]; servesClients: boolean; clientId: string | null }) => boolean;
  /** A different label key for some people. */
  labelKey?: (p: string[], clientId: string | null) => string;
}

const rules: EntryRule[] = [
  { key: "home", group: "home", href: "/", icon: "home", shown: () => true },
  // Self-service: what everyone uses (requesters first, staff for their own needs too).
  { key: "catalog", group: "selfService", href: "/catalog", icon: "catalog", shown: (c) => moduleShown(c.licensed, modules.serviceCatalog) },
  // Decision 6 of the UI redesign plan: requesters' entries are Home, Request a service, Report a problem, My tickets, Help and Contact us.
  { key: "reportProblem", group: "selfService", href: "/my-incidents/new", icon: "report", testId: "nav-report-problem", shown: (c) => c.p !== null && moduleShown(c.licensed, modules.portal) },
  {
    key: "myTickets", group: "selfService", href: "/my-tickets", icon: "tickets", also: ["/my-incidents", "/my-requests", "/my-voice", "/my-assets", "/surveys"],
    shown: (c) => c.p !== null && moduleShown(c.licensed, modules.portal),
  },
  { key: "contact", group: "selfService", href: "/contact", icon: "contact", shown: (c) => moduleShown(c.licensed, modules.customerVoice) },
  { key: "approvals", group: "selfService", href: "/approvals", icon: "approvals", shown: (c) => c.p !== null },
  // Service desk.
  { key: "workspace", group: "serviceDesk", href: "/workspace", icon: "workspace", shown: (c) => c.has("incidents.read") },
  { key: "incidents", group: "serviceDesk", href: "/incidents", icon: "incidents", shown: (c) => c.has("incidents.read") },
  { key: "chats", group: "serviceDesk", href: "/chats", icon: "chats", shown: (c) => c.has("chat.handle") },
  // Task S2: co-browse sessions and "Join with a code" (cobrowse.use is granted only with module 31).
  { key: "cobrowse", group: "serviceDesk", href: "/cobrowse", icon: "cobrowse", testId: "nav-cobrowse", shown: (c) => c.has("cobrowse.use") },
  // Task T1: the clients a managed service provider serves.
  { key: "clients", group: "serviceDesk", href: "/clients", icon: "clients", testId: "nav-clients", shown: (c) => c.servesClients },
  // Task T3: time logged on tickets (time.log is granted only with module 30).
  { key: "time", group: "serviceDesk", href: "/time", icon: "time", testId: "nav-time", shown: (c) => c.has("time.log") && c.servesClients },
  { key: "customerVoice", group: "serviceDesk", href: "/customer-voice", icon: "voice", shown: (c) => c.has("voice.read") },
  { key: "records", group: "serviceDesk", href: "/records", icon: "records", testId: "nav-records", shown: (c) => c.p !== null && hasRecordPermission(c.p) },
  { key: "apps", group: "serviceDesk", href: "/apps", icon: "apps", testId: "nav-apps", shown: (c) => c.appCount > 0 },
  { key: "aiApprovals", group: "serviceDesk", href: "/ai-approvals", icon: "aiApprovals", shown: (c) => c.p !== null && canDecideAiActions(c.p) },
  // Requests.
  { key: "requests", group: "requests", href: "/requests", icon: "requests", shown: (c) => c.has("requests.read") },
  { key: "tasks", group: "requests", href: "/tasks", icon: "tasks", shown: (c) => c.has("requests.edit") },
  { key: "payments", group: "requests", href: "/payments", icon: "payments", shown: (c) => c.has("payments.read") },
  // Knowledge.
  { key: "help", group: "knowledge", href: "/help", icon: "help", shown: (c) => moduleShown(c.licensed, modules.knowledge) },
  { key: "knowledge", group: "knowledge", href: "/knowledge", icon: "knowledge", shown: (c) => c.p !== null && isKnowledgeStaff(c.p) },
  { key: "knownErrors", group: "knowledge", href: "/known-errors", icon: "knownErrors", shown: (c) => c.has("problems.read") },
  // Problems and changes.
  { key: "problems", group: "problemsChanges", href: "/problems", icon: "problems", testId: "nav-problems", shown: (c) => c.has("problems.read") },
  { key: "changes", group: "problemsChanges", href: "/changes", icon: "changes", testId: "nav-changes", shown: (c) => c.has("changes.read") },
  { key: "reviews", group: "problemsChanges", href: "/reviews", icon: "reviews", testId: "nav-reviews", shown: (c) => c.has("reviews.read") },
  // Operations.
  { key: "events", group: "operations", href: "/events", icon: "events", testId: "nav-events", shown: (c) => c.has("events.read") },
  // Task R1: approved runbooks and their runs (granted only with module 29).
  { key: "runbooks", group: "operations", href: "/runbooks", icon: "runbooks", testId: "nav-runbooks", shown: (c) => c.has("runbooks.run") || c.has("runbooks.manage") || c.has("runbooks.approve") },
  { key: "statusPage", group: "operations", href: "/status-page", icon: "statusPage", testId: "nav-status-page", shown: (c) => c.has("statuspage.manage") },
  // CMDB and assets.
  { key: "cmdb", group: "cmdbAssets", href: "/cmdb", icon: "cmdb", testId: "nav-cmdb", shown: (c) => c.has("cmdb.read") },
  { key: "assets", group: "cmdbAssets", href: "/assets", icon: "assets", testId: "nav-assets", shown: (c) => c.has("assets.read") || c.has("assets.manage") },
  // Reports and insight.
  {
    key: "reports", group: "reports", href: "/reports", icon: "reports", testId: "nav-reports", shown: (c) => c.p !== null && canSeeReports(c.p, c.clientId),
    labelKey: (p, clientId) => (seesDashboards(p, clientId) ? "reports" : "myPerformance"),
  },
  // Task Q2: ISO/IEC 20000-1 evidence (evidence.read is granted only with module 32).
  { key: "evidence", group: "reports", href: "/reports/evidence", icon: "evidence", testId: "nav-evidence", shown: (c) => c.has("evidence.read") },
  { key: "improvement", group: "reports", href: "/improvement", icon: "improvement", testId: "nav-improvement", shown: (c) => c.has("improvement.read") },
  { key: "wellbeing", group: "reports", href: "/wellbeing", icon: "wellbeing", testId: "nav-wellbeing", shown: (c) => c.has("wellbeing.read") },
  // Administration.
  { key: "adminHome", group: "administration", href: "/admin", icon: "adminHome", testId: "nav-admin-home", shown: (c) => isAdministrator(c.p) },
  { key: "settings", group: "administration", href: "/settings", icon: "settings", shown: (c) => c.settings },
  { key: "privacyRequests", group: "administration", href: "/privacy-requests", icon: "privacy", testId: "nav-privacy-requests", shown: (c) => c.has("privacy.requests") },
];

export const groupOrder: NavGroupKey[] = [
  "home", "selfService", "serviceDesk", "requests", "knowledge", "problemsChanges", "operations", "cmdbAssets", "reports", "administration",
];

/**
 * The groups and entries a person sees, in order; empty groups are left out. `label` turns a key
 * (`nav.<key>` or `groups.<key>`) into the person's language.
 */
export function navigationFor(context: NavContext, label: (key: string) => string): NavGroup[] {
  const p = context.permissions;
  const c = {
    p, licensed: context.licensed, appCount: context.appCount, settings: context.settings, servesClients: !!context.servesClients, clientId: context.clientId ?? null,
    has: (permission: string) => p !== null && p.includes(permission),
  };
  return groupOrder
    .map((group) => ({
      key: group,
      label: label(`groups.${group}`),
      entries: rules
        .filter((r) => r.group === group && r.shown(c))
        .map((r): NavEntry => ({ key: r.key, href: r.href, icon: r.icon, testId: r.testId, also: r.also, label: label(`nav.${r.labelKey && p ? r.labelKey(p, context.clientId ?? null) : r.key}`) }))
        .concat(group === "administration" && context.settings ? settingsCategoryEntries(context.settingsCategories ?? []) : []),
    }))
    .filter((g) => g.entries.length > 0);
}

/** Task U4: each Settings category as an Administration entry whose children are its sections. */
function settingsCategoryEntries(categories: SettingsNavCategory[]): NavEntry[] {
  return categories.map((c) => ({ key: `settings-${c.key}`, href: `/settings#settings-${c.key}`, icon: c.icon, label: c.label, testId: `nav-settings-${c.key}`, children: c.entries }));
}

/** Every entry, the children of disclosures included (those with children are not pages themselves). */
export type PlacedEntry = NavEntry & { group: NavGroup; parent: NavEntry | null };

export function allEntries(groups: NavGroup[]): PlacedEntry[] {
  return groups.flatMap((group) =>
    group.entries.flatMap((entry): PlacedEntry[] =>
      entry.children
        ? entry.children.map((child) => ({ ...child, group, parent: entry }))
        : [{ ...entry, group, parent: null }],
    ),
  );
}

/** Where a path is: its entry, the entry's group and, for Settings sections, its category. */
export function trailForPath(groups: NavGroup[], path: string): { group: NavGroup; parent: NavEntry | null; entry: NavEntry } | null {
  const entry = entryForPath(groups, path);
  if (!entry) return null;
  const found = allEntries(groups).find((e) => e.key === entry.key);
  return found ? { group: found.group, parent: found.parent, entry } : null;
}

/** The entry a path belongs to: the longest matching `href` (so `/changes/calendar` is Changes). */
export function entryForPath(groups: NavGroup[], path: string): NavEntry | null {
  let best: NavEntry | null = null;
  let bestLength = 0;
  const under = (href: string) => (href === "/" ? path === "/" : path === href || path.startsWith(`${href}/`));
  for (const entry of allEntries(groups)) {
    for (const href of [entry.href, ...(entry.also ?? [])]) {
      if (under(href) && (!best || href.length > bestLength)) {
        best = entry;
        bestLength = href.length;
      }
    }
  }
  return best;
}

/** What a person may create from the top bar's Create menu (UI-1). */
export interface CreateAction {
  key: string;
  href: string;
  label: string;
}

export function createActionsFor(context: NavContext, label: (key: string) => string): CreateAction[] {
  const p = context.permissions;
  const has = (permission: string) => p !== null && p.includes(permission);
  const actions: { key: string; href: string; shown: boolean }[] = [
    { key: "reportProblem", href: "/my-incidents/new", shown: p !== null && moduleShown(context.licensed, modules.portal) },
    // Task S1: "Record my screen" opens Report an incident with the recorder (module 31).
    { key: "recordScreen", href: "/my-incidents/new?record=1", shown: p !== null && !has("incidents.edit") && context.licensed !== undefined && context.licensed.includes(modules.recordingCobrowse) && moduleShown(context.licensed, modules.portal) },
    { key: "requestService", href: "/catalog", shown: moduleShown(context.licensed, modules.serviceCatalog) },
    { key: "contactUs", href: "/contact", shown: moduleShown(context.licensed, modules.customerVoice) },
    { key: "logIncident", href: "/incidents/new", shown: has("incidents.create") },
    { key: "problem", href: "/problems/new", shown: has("problems.edit") },
    { key: "change", href: "/changes/new", shown: has("changes.edit") },
    { key: "configurationItem", href: "/cmdb/new", shown: has("cmdb.manage") },
    { key: "asset", href: "/assets/new", shown: has("assets.manage") },
    { key: "improvementItem", href: "/improvement/new", shown: has("improvement.manage") },
    { key: "client", href: "/clients/new", shown: has("clients.manage") && !!context.servesClients },
  ];
  return actions.filter((a) => a.shown).map((a) => ({ key: a.key, href: a.href, label: label(`create.${a.key}`) }));
}

const categoryIcons: Record<SettingsCategory, NavIcon> = {
  organisation: "organisation", peopleAccess: "peopleAccess", serviceDesk: "serviceDesk", catalog: "catalogForms", channels: "channels",
  operations: "operations", experience: "experience", platform: "platform", installation: "installation",
};

/**
 * Task U4: the Settings sections a person may open as the Administration area's categories.
 * `title` and `keywords` translate a section key; `category` a category key.
 */
export function settingsNavigation(
  sections: readonly SettingsSection[],
  category: (key: SettingsCategory) => string,
  title: (key: SettingsSection["key"]) => string,
  keywords: (key: SettingsSection["key"]) => string[] = () => [],
): SettingsNavCategory[] {
  return sectionsByCategory(sections).map((g) => ({
    key: g.category,
    label: category(g.category),
    icon: categoryIcons[g.category],
    entries: g.sections.map((s) => ({ key: `settings.${s.key}`, href: s.href, icon: "settings" as NavIcon, label: title(s.key), keywords: keywords(s.key), testId: `nav-section-${s.key}` })),
  }));
}
