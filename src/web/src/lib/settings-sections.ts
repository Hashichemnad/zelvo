/**
 * Sections of Settings. Each later module adds its own (forms, SLAs, workflows, branding, catalog,
 * payments, AI); a user sees the sections whose permission one of their roles holds.
 */
/** Task U4: the groups of Settings, in the order of the side navigation and the settings index. */
export const settingsCategories = [
  "organisation", "peopleAccess", "serviceDesk", "catalog", "channels", "operations", "experience", "platform", "installation",
] as const;
export type SettingsCategory = (typeof settingsCategories)[number];

export interface SettingsSection {
  /** Key under `settings.sections` in the translation files. */
  key:
    | "language"
    | "clientMode"
    | "clients"
    | "clientAccess"
    | "eventRules"
    | "automation"
    | "statusPage"
    | "branding"
    | "signIn"
    | "users"
    | "roles"
    | "groups"
    | "categories"
    | "locations"
    | "skills"
    | "departments"
    | "assignment"
    | "slaPolicies"
    | "businessCalendars"
    | "customerGroups"
    | "incidents"
    | "attachments"
    | "forms"
    | "fieldSets"
    | "catalog"
    | "cmdb"
    | "assets"
    | "problems"
    | "changes"
    | "recordTypes"
    | "apps"
    | "dataLists"
    | "scripts"
    | "customerVoice"
    | "wellbeing"
    | "improvement"
    | "reviews"
    | "recording"
    | "time"
    | "surveys"
    | "experienceTargets"
    | "knowledge"
    | "notifications"
    | "cannedResponses"
    | "mailboxes"
    | "liveChat"
    | "messaging"
    | "connectors"
    | "monitoring"
    | "search"
    | "integrations"
    | "ai"
    | "importExport"
    | "workflows"
    | "payments"
    | "privacy"
    | "translations"
    | "reports"
    | "setup"
    | "license"
    | "updates";
  /** Task U4: the group of the side navigation's Administration area and of the settings index. */
  category: SettingsCategory;
  /** Path below /[locale]. */
  href: string;
  /** Permission needed to open the section. */
  permission: string;
  /** Other permissions that also open it. */
  orPermissions?: readonly string[];
}

export const settingsSections: readonly SettingsSection[] = [
  // Task F2: the setup wizard and department templates lead a new tenant to go-live.
  { key: "setup", category: "organisation", href: "/setup", permission: "setup.manage" },
  // Task F3: the installation's license (operator tenant only; the API decides).
  { key: "license", category: "installation", href: "/settings/license", permission: "installation.manage" },
  // Task F4: offline update packages for the whole installation.
  { key: "updates", category: "installation", href: "/settings/updates", permission: "installation.manage" },
  { key: "language", category: "organisation", href: "/settings/language", permission: "settings.manage" },
  // Task T1: multi-client (MSP) mode, the clients and who serves them (module 30).
  { key: "clientMode", category: "organisation", href: "/settings/client-mode", permission: "clients.manage" },
  { key: "clients", category: "organisation", href: "/clients", permission: "clients.manage" },
  // Task F1: white-label branding, custom domains and the email sender domain.
  { key: "branding", category: "organisation", href: "/settings/branding", permission: "branding.manage" },
  { key: "signIn", category: "peopleAccess", href: "/settings/sign-in", permission: "identity.manage" },
  { key: "users", category: "peopleAccess", href: "/settings/users", permission: "users.read" },
  { key: "clientAccess", category: "peopleAccess", href: "/settings/client-access", permission: "clients.manage" },
  { key: "roles", category: "peopleAccess", href: "/settings/roles", permission: "roles.manage" },
  { key: "groups", category: "peopleAccess", href: "/settings/groups", permission: "directory.read" },
  { key: "categories", category: "serviceDesk", href: "/settings/categories", permission: "directory.read" },
  { key: "locations", category: "organisation", href: "/settings/locations", permission: "directory.read" },
  { key: "skills", category: "peopleAccess", href: "/settings/skills", permission: "directory.read" },
  { key: "departments", category: "organisation", href: "/settings/departments", permission: "directory.read" },
  { key: "assignment", category: "serviceDesk", href: "/settings/assignment", permission: "directory.read" },
  { key: "slaPolicies", category: "serviceDesk", href: "/settings/sla-policies", permission: "directory.read" },
  { key: "businessCalendars", category: "organisation", href: "/settings/business-calendars", permission: "directory.read" },
  { key: "customerGroups", category: "peopleAccess", href: "/settings/customer-groups", permission: "directory.read" },
  { key: "incidents", category: "serviceDesk", href: "/settings/incidents", permission: "settings.manage" },
  { key: "attachments", category: "serviceDesk", href: "/settings/attachments", permission: "settings.manage" },
  { key: "forms", category: "catalog", href: "/settings/forms", permission: "forms.manage" },
  { key: "fieldSets", category: "catalog", href: "/settings/field-sets", permission: "forms.manage" },
  // Task C2: managers build the catalog; publishers review and approve services.
  { key: "catalog", category: "catalog", href: "/settings/catalog", permission: "catalog.manage", orPermissions: ["catalog.publish"] },
  // Task G1: CMDB classes, attributes and relationship types (module 18).
  { key: "cmdb", category: "operations", href: "/settings/cmdb", permission: "cmdb.manage" },
  // Task G3: generated asset tags and expiry alerts.
  { key: "assets", category: "operations", href: "/settings/assets", permission: "assets.manage" },
  // Task H1: the known error prefix and the fishbone template (module 16).
  { key: "problems", category: "serviceDesk", href: "/settings/problems", permission: "problems.manage" },
  // Task H3: the risk questionnaire, approval paths, blackout periods and standard changes (module 17).
  { key: "changes", category: "serviceDesk", href: "/settings/changes", permission: "changes.manage" },
  // Task N1: event rules and the grouping of alerts (module 22).
  { key: "eventRules", category: "operations", href: "/settings/event-rules", permission: "events.manage" },
  // Task N3: the public status page, its components and automatic publishing (module 26).
  // Task R1: rules for runbooks (module 29).
  { key: "automation", category: "operations", href: "/settings/automation", permission: "runbooks.manage" },
  { key: "statusPage", category: "operations", href: "/settings/status-page", permission: "statuspage.manage" },
  // Task K2: custom record types on the ticket core (module 20).
  { key: "recordTypes", category: "platform", href: "/settings/record-types", permission: "recordtypes.manage" },
  // Task K3: the low-code app builder and data lists (module 20).
  { key: "apps", category: "platform", href: "/settings/apps", permission: "apps.manage" },
  { key: "dataLists", category: "platform", href: "/settings/data-lists", permission: "apps.manage" },
  // Task X1: sandboxed server-side scripts (module 28).
  { key: "scripts", category: "platform", href: "/settings/scripts", permission: "scripts.manage" },
  { key: "customerVoice", category: "experience", href: "/settings/customer-voice", permission: "voice.manage" },
  // Task C3: the no-code builder for assignment, approval and notification rules.
  { key: "workflows", category: "catalog", href: "/settings/workflows", permission: "workflows.manage" },
  // Task E8: online payments and gateways.
  { key: "payments", category: "catalog", href: "/settings/payments", permission: "payments.manage" },
  // Task F5: the privacy notice, consent purposes and retention periods (UAE PDPL).
  { key: "privacy", category: "organisation", href: "/settings/privacy", permission: "privacy.manage" },
  // Task K4: agent wellbeing, off by default (UAE PDPL).
  { key: "wellbeing", category: "experience", href: "/settings/wellbeing", permission: "wellbeing.manage" },
  // Task P2: customer voice themes and the improvement register (module 25).
  { key: "improvement", category: "experience", href: "/settings/improvement", permission: "improvement.manage" },
  // Task P1: post-incident reviews offered or required (module 24).
  { key: "reviews", category: "serviceDesk", href: "/settings/reviews", permission: "settings.manage" },
  // Task S1: screen recording and, with S2, co-browse of the portal (module 31).
  { key: "recording", category: "serviceDesk", href: "/settings/recording", permission: "settings.manage" },
  // Task T3: kinds of work and how long people change their own time (module 30).
  { key: "time", category: "serviceDesk", href: "/settings/time", permission: "settings.manage" },
  // Task P3: experience surveys and experience targets (XLAs) (module 25).
  { key: "surveys", category: "experience", href: "/settings/surveys", permission: "surveys.manage" },
  { key: "experienceTargets", category: "experience", href: "/settings/experience-targets", permission: "xla.manage" },
  { key: "knowledge", category: "serviceDesk", href: "/settings/knowledge", permission: "settings.manage" },
  { key: "notifications", category: "channels", href: "/settings/notifications", permission: "notifications.manage" },
  // Task B4: everyone who works on incidents keeps their own; leads and administrators share them.
  { key: "cannedResponses", category: "serviceDesk", href: "/settings/canned-responses", permission: "incidents.edit" },
  { key: "mailboxes", category: "channels", href: "/settings/mailboxes", permission: "channels.manage" },
  { key: "liveChat", category: "channels", href: "/settings/chat", permission: "channels.manage" },
  // Task E3: WhatsApp, SMS gateways and the Teams app.
  { key: "messaging", category: "channels", href: "/settings/messaging", permission: "channels.manage" },
  { key: "search", category: "platform", href: "/settings/search", permission: "search.manage" },
  { key: "integrations", category: "platform", href: "/settings/integrations", permission: "integrations.manage" },
  // Task E7: identity, CRM and REST connectors, and monitoring alerts.
  { key: "connectors", category: "platform", href: "/settings/connectors", permission: "connectors.manage" },
  { key: "monitoring", category: "operations", href: "/settings/monitoring", permission: "connectors.manage" },
  { key: "ai", category: "platform", href: "/settings/ai", permission: "ai.manage" },
  { key: "importExport", category: "peopleAccess", href: "/settings/import-export", permission: "users.manage" },
  // Task F2: targets of the dashboards.
  { key: "reports", category: "experience", href: "/settings/reports", permission: "reports.manage" },
  { key: "translations", category: "organisation", href: "/settings/translations", permission: "translations.read" },
];

/** Task T2: settings of the whole organisation that a client's administrator does not see although they hold the permission. */
const organisationOnly: readonly SettingsSection["key"][] = ["statusPage"];

/** Sections the user may open, in menu order. */
export function sectionsFor(permissions: readonly string[], clientId: string | null = null): SettingsSection[] {
  const held = new Set(permissions);
  return settingsSections.filter((section) => !(clientId && organisationOnly.includes(section.key))).filter((section) => held.has(section.permission) || (section.orPermissions ?? []).some((p) => held.has(p)));
}

/** The sections a person may open, grouped by category in the categories' order (empty ones left out). */
export function sectionsByCategory(sections: readonly SettingsSection[]): { category: SettingsCategory; sections: SettingsSection[] }[] {
  return settingsCategories
    .map((category) => ({ category, sections: sections.filter((s) => s.category === category) }))
    .filter((g) => g.sections.length > 0);
}

/** The section a path belongs to: the longest matching `href`. */
export function sectionForPath(sections: readonly SettingsSection[], path: string): SettingsSection | null {
  let best: SettingsSection | null = null;
  for (const section of sections) {
    if ((path === section.href || path.startsWith(`${section.href}/`)) && (!best || section.href.length > best.href.length)) best = section;
  }
  return best;
}
