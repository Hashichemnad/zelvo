/**
 * Sections of Settings. Each later module adds its own (forms, SLAs, workflows, branding, catalog,
 * payments, AI); a user sees the sections whose permission one of their roles holds.
 */
export interface SettingsSection {
  /** Key under `settings.sections` in the translation files. */
  key:
    | "language"
    | "eventRules"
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
  /** Path below /[locale]. */
  href: string;
  /** Permission needed to open the section. */
  permission: string;
  /** Other permissions that also open it. */
  orPermissions?: readonly string[];
}

export const settingsSections: readonly SettingsSection[] = [
  // Task F2: the setup wizard and department templates lead a new tenant to go-live.
  { key: "setup", href: "/setup", permission: "setup.manage" },
  // Task F3: the installation's license (operator tenant only; the API decides).
  { key: "license", href: "/settings/license", permission: "installation.manage" },
  // Task F4: offline update packages for the whole installation.
  { key: "updates", href: "/settings/updates", permission: "installation.manage" },
  { key: "language", href: "/settings/language", permission: "settings.manage" },
  // Task F1: white-label branding, custom domains and the email sender domain.
  { key: "branding", href: "/settings/branding", permission: "branding.manage" },
  { key: "signIn", href: "/settings/sign-in", permission: "identity.manage" },
  { key: "users", href: "/settings/users", permission: "users.read" },
  { key: "roles", href: "/settings/roles", permission: "roles.manage" },
  { key: "groups", href: "/settings/groups", permission: "directory.read" },
  { key: "categories", href: "/settings/categories", permission: "directory.read" },
  { key: "locations", href: "/settings/locations", permission: "directory.read" },
  { key: "skills", href: "/settings/skills", permission: "directory.read" },
  { key: "departments", href: "/settings/departments", permission: "directory.read" },
  { key: "assignment", href: "/settings/assignment", permission: "directory.read" },
  { key: "slaPolicies", href: "/settings/sla-policies", permission: "directory.read" },
  { key: "businessCalendars", href: "/settings/business-calendars", permission: "directory.read" },
  { key: "customerGroups", href: "/settings/customer-groups", permission: "directory.read" },
  { key: "incidents", href: "/settings/incidents", permission: "settings.manage" },
  { key: "attachments", href: "/settings/attachments", permission: "settings.manage" },
  { key: "forms", href: "/settings/forms", permission: "forms.manage" },
  { key: "fieldSets", href: "/settings/field-sets", permission: "forms.manage" },
  // Task C2: managers build the catalog; publishers review and approve services.
  { key: "catalog", href: "/settings/catalog", permission: "catalog.manage", orPermissions: ["catalog.publish"] },
  // Task G1: CMDB classes, attributes and relationship types (module 18).
  { key: "cmdb", href: "/settings/cmdb", permission: "cmdb.manage" },
  // Task G3: generated asset tags and expiry alerts.
  { key: "assets", href: "/settings/assets", permission: "assets.manage" },
  // Task H1: the known error prefix and the fishbone template (module 16).
  { key: "problems", href: "/settings/problems", permission: "problems.manage" },
  // Task H3: the risk questionnaire, approval paths, blackout periods and standard changes (module 17).
  { key: "changes", href: "/settings/changes", permission: "changes.manage" },
  // Task N1: event rules and the grouping of alerts (module 22).
  { key: "eventRules", href: "/settings/event-rules", permission: "events.manage" },
  // Task N3: the public status page, its components and automatic publishing (module 26).
  { key: "statusPage", href: "/settings/status-page", permission: "statuspage.manage" },
  // Task K2: custom record types on the ticket core (module 20).
  { key: "recordTypes", href: "/settings/record-types", permission: "recordtypes.manage" },
  // Task K3: the low-code app builder and data lists (module 20).
  { key: "apps", href: "/settings/apps", permission: "apps.manage" },
  { key: "dataLists", href: "/settings/data-lists", permission: "apps.manage" },
  // Task X1: sandboxed server-side scripts (module 28).
  { key: "scripts", href: "/settings/scripts", permission: "scripts.manage" },
  { key: "customerVoice", href: "/settings/customer-voice", permission: "voice.manage" },
  // Task C3: the no-code builder for assignment, approval and notification rules.
  { key: "workflows", href: "/settings/workflows", permission: "workflows.manage" },
  // Task E8: online payments and gateways.
  { key: "payments", href: "/settings/payments", permission: "payments.manage" },
  // Task F5: the privacy notice, consent purposes and retention periods (UAE PDPL).
  { key: "privacy", href: "/settings/privacy", permission: "privacy.manage" },
  // Task K4: agent wellbeing, off by default (UAE PDPL).
  { key: "wellbeing", href: "/settings/wellbeing", permission: "wellbeing.manage" },
  // Task P2: customer voice themes and the improvement register (module 25).
  { key: "improvement", href: "/settings/improvement", permission: "improvement.manage" },
  // Task P1: post-incident reviews offered or required (module 24).
  { key: "reviews", href: "/settings/reviews", permission: "settings.manage" },
  // Task P3: experience surveys and experience targets (XLAs) (module 25).
  { key: "surveys", href: "/settings/surveys", permission: "surveys.manage" },
  { key: "experienceTargets", href: "/settings/experience-targets", permission: "xla.manage" },
  { key: "knowledge", href: "/settings/knowledge", permission: "settings.manage" },
  { key: "notifications", href: "/settings/notifications", permission: "notifications.manage" },
  // Task B4: everyone who works on incidents keeps their own; leads and administrators share them.
  { key: "cannedResponses", href: "/settings/canned-responses", permission: "incidents.edit" },
  { key: "mailboxes", href: "/settings/mailboxes", permission: "channels.manage" },
  { key: "liveChat", href: "/settings/chat", permission: "channels.manage" },
  // Task E3: WhatsApp, SMS gateways and the Teams app.
  { key: "messaging", href: "/settings/messaging", permission: "channels.manage" },
  { key: "search", href: "/settings/search", permission: "search.manage" },
  { key: "integrations", href: "/settings/integrations", permission: "integrations.manage" },
  // Task E7: identity, CRM and REST connectors, and monitoring alerts.
  { key: "connectors", href: "/settings/connectors", permission: "connectors.manage" },
  { key: "monitoring", href: "/settings/monitoring", permission: "connectors.manage" },
  { key: "ai", href: "/settings/ai", permission: "ai.manage" },
  { key: "importExport", href: "/settings/import-export", permission: "users.manage" },
  // Task F2: targets of the dashboards.
  { key: "reports", href: "/settings/reports", permission: "reports.manage" },
  { key: "translations", href: "/settings/translations", permission: "translations.read" },
];

/** Sections the user may open, in menu order. */
export function sectionsFor(permissions: readonly string[]): SettingsSection[] {
  const held = new Set(permissions);
  return settingsSections.filter((section) => held.has(section.permission) || (section.orPermissions ?? []).some((p) => held.has(p)));
}
