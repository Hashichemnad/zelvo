/**
 * The integration library (module 27, task X3) as the API returns it: connector packages, their
 * declaration of what they read and write, previews before approval and installed packages. The
 * server is Zelvo.Api/Library; keep the two equal.
 */
import type { Bilingual } from "./incidents";

export type LibraryPackageStatus = "Pending" | "Installed" | "Superseded" | "Discarded" | "Removed";
export type LibraryInstallStatus = "NeedsConfiguration" | "Active" | "Removed";
export type LibraryItemKind = "Connector" | "MonitoringSource" | "Lookup" | "Script" | "CrmMapping";

export interface ConnectorText { en: string | null; ar: string | null }

export interface ConnectorDeclaration {
  permissions: string[];
  reads: { resource: string; fields: string[] }[];
  writes: { resource: string; fields: string[] }[];
  hosts: string[];
  secrets: { key: string; name: ConnectorText; description: ConnectorText | null }[];
  settings: { key: string; name: ConnectorText; description: ConnectorText | null; kind: "url" | "host" | "text"; required: boolean }[];
  scripts: string[];
  actions: string[];
}

export interface PackageSummary {
  id: string;
  key: string;
  version: string;
  name: Bilingual;
  description: Bilingual;
  publisher: string;
  status: LibraryPackageStatus;
  fileName: string | null;
  sha256: string;
  importedAt: string;
}

export interface LibraryInstallSummary {
  key: string;
  version: string;
  name: Bilingual;
  publisher: string;
  status: LibraryInstallStatus;
  configuredAt: string | null;
  updatedAt: string;
}

export interface LibraryState {
  installed: LibraryInstallSummary[];
  pending: PackageSummary[];
  inbox: { fileName: string; size: number; modifiedAt: string }[];
  maxBytes: number;
}

export interface LibraryPreviewItem {
  choice: string;
  kind: LibraryItemKind;
  key: string;
  name: ConnectorText | null;
  exists: boolean;
  existing: string | null;
}

export interface LibraryMore {
  permissions: string[];
  hosts: string[];
  secrets: string[];
  settings: string[];
  scripts: string[];
  writes: string[];
  any: boolean;
}

export interface LibraryProblem { path: string; code: string; message: string }

export interface LibraryPreview {
  package: PackageSummary;
  declaration: ConnectorDeclaration;
  installedVersion: string | null;
  more: LibraryMore | null;
  items: LibraryPreviewItem[];
  connectors: { key: string; name: ConnectorText | null; baseUrl: string | null; auth: string | null; operations: { key: string; name: ConnectorText; method: string; path: string }[] }[];
  scripts: { key: string; name: ConnectorText | null; role: string; scopes: string[]; hosts: string[]; secrets: string[]; schedule: string | null }[];
  problems: LibraryProblem[];
}

export interface LibraryItem {
  kind: LibraryItemKind;
  key: string;
  entityId: string;
  name: string | null;
  on: boolean;
  items: number | null;
  refreshedAt: string | null;
  error: string | null;
}

export interface LibraryInstall {
  key: string;
  package: PackageSummary;
  status: LibraryInstallStatus;
  declaration: ConnectorDeclaration;
  settings: Record<string, string>;
  secretsSet: string[];
  configuredAt: string | null;
  items: LibraryItem[];
  versions: { id: string; version: string; status: LibraryPackageStatus; importedAt: string; decidedAt: string | null }[];
  etag: string;
}

/** The text in the language asked for, else the other. */
export function textOf(text: ConnectorText | null | undefined, locale: "en" | "ar"): string {
  if (!text) return "";
  return (locale === "ar" ? text.ar ?? text.en : text.en ?? text.ar) ?? "";
}
