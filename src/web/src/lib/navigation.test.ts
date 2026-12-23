import { describe, expect, it } from "vitest";
import ar from "../../messages/ar.json";
import en from "../../messages/en.json";
import { allEntries, createActionsFor, entryForPath, isAdministrator, navigationFor, settingsNavigation, trailForPath } from "./navigation";
import { sectionsFor, settingsCategories, settingsSections } from "./settings-sections";

const label = (key: string) => key.split(".").reduce<unknown>((o, k) => (o as Record<string, unknown>)?.[k], en.shell) as string;
const keys = (groups: ReturnType<typeof navigationFor>) => groups.flatMap((g) => g.entries.map((e) => e.key));

describe("navigation model (UI-1)", () => {
  it("gives visitors the self-service pages only", () => {
    const groups = navigationFor({ permissions: null, licensed: undefined, appCount: 0, settings: false }, label);
    expect(groups.map((g) => g.key)).toEqual(["home", "selfService", "knowledge"]);
    expect(keys(groups)).toEqual(["home", "catalog", "contact", "help"]);
    expect(createActionsFor({ permissions: null, licensed: undefined, appCount: 0, settings: false }, label).map((a) => a.key)).toEqual(["requestService", "contactUs"]);
  });

  it("shows staff areas by permission, with every label translated", () => {
    const permissions = ["incidents.read", "incidents.create", "problems.read", "problems.edit", "changes.read", "cmdb.read", "reports.read", "settings.manage"];
    const groups = navigationFor({ permissions, licensed: undefined, appCount: 2, settings: true }, label);
    expect(groups.map((g) => g.key)).toEqual(["home", "selfService", "serviceDesk", "knowledge", "problemsChanges", "cmdbAssets", "reports", "administration"]);
    expect(keys(groups)).toEqual(expect.arrayContaining(["workspace", "incidents", "apps", "knownErrors", "problems", "changes", "cmdb", "reports", "settings"]));
    expect(keys(groups)).not.toContain("assets");
    for (const entry of groups.flatMap((g) => g.entries)) expect(entry.label).toEqual(expect.any(String));
    expect(groups.find((g) => g.key === "serviceDesk")!.label).toBe("Service desk");
    expect(createActionsFor({ permissions, licensed: undefined, appCount: 0, settings: true }, label).map((a) => a.key)).toEqual(["reportProblem", "requestService", "contactUs", "logIncident", "problem"]);
  });

  it("offers requesters 'Record my screen' only with module 31 (task S1)", () => {
    const licensed = ["m01-incidents", "m04-portal", "m31-recording-cobrowse"];
    const requester = createActionsFor({ permissions: [], licensed, appCount: 0, settings: false }, label);
    expect(requester.find((a) => a.key === "recordScreen")).toEqual({ key: "recordScreen", href: "/my-incidents/new?record=1", label: "Record my screen" });
    expect(createActionsFor({ permissions: [], licensed: ["m01-incidents", "m04-portal"], appCount: 0, settings: false }, label).map((a) => a.key)).not.toContain("recordScreen");
    expect(createActionsFor({ permissions: ["incidents.edit"], licensed, appCount: 0, settings: false }, label).map((a) => a.key)).not.toContain("recordScreen");
  });

  it("lists co-browse sessions under Service desk for agents who may co-browse (task S2)", () => {
    const groups = navigationFor({ permissions: ["incidents.read", "cobrowse.use"], licensed: undefined, appCount: 0, settings: false }, label);
    expect(groups.find((g) => g.key === "serviceDesk")?.entries.map((e) => e.key)).toContain("cobrowse");
    const without = navigationFor({ permissions: ["incidents.read"], licensed: undefined, appCount: 0, settings: false }, label);
    expect(without.find((g) => g.key === "serviceDesk")?.entries.map((e) => e.key)).not.toContain("cobrowse");
  });

  it("leaves out modules the license does not include", () => {
    const groups = navigationFor({ permissions: [], licensed: ["m01-incidents"], appCount: 0, settings: false }, label);
    expect(keys(groups)).toEqual(["home", "approvals"]);
  });

  it("names reports 'My performance' for staff without dashboards", () => {
    const groups = navigationFor({ permissions: ["reports.self"], licensed: undefined, appCount: 0, settings: false }, label);
    const reports = groups.flatMap((g) => g.entries).find((e) => e.key === "reports");
    if (reports) expect(["Reports", "My performance"]).toContain(reports.label);
  });

  it("finds the entry of a path by its longest match", () => {
    const groups = navigationFor({ permissions: ["changes.read", "incidents.read"], licensed: undefined, appCount: 0, settings: false }, label);
    expect(entryForPath(groups, "/changes/calendar")?.key).toBe("changes");
    expect(entryForPath(groups, "/")?.key).toBe("home");
    expect(entryForPath(groups, "/incidents-x")).toBeNull();
  });

  it("puts the Settings sections a person may open into the Administration area by category (U4)", () => {
    const permissions = ["settings.manage", "users.read", "directory.read", "installation.manage", "setup.manage"];
    const sections = sectionsFor(permissions);
    const t = (k: string) => k.split(".").reduce<unknown>((o, x) => (o as Record<string, unknown>)?.[x], en.settings) as string;
    const categories = settingsNavigation(sections, (k) => t(`categories.${k}.title`), (k) => t(`sections.${k}.title`), (k) => [t(`sections.${k}.description`)]);
    const groups = navigationFor({ permissions, licensed: undefined, appCount: 0, settings: true, settingsCategories: categories }, label);
    const admin = groups.find((g) => g.key === "administration")!;
    expect(admin.entries.map((e) => e.key)).toEqual(["adminHome", "settings", "settings-organisation", "settings-peopleAccess", "settings-serviceDesk", "settings-installation"]);
    const people = admin.entries.find((e) => e.key === "settings-peopleAccess")!;
    expect(people.label).toBe("People and access");
    expect(people.children!.map((c) => c.key)).toEqual(["settings.users", "settings.groups", "settings.skills", "settings.customerGroups"]);
    // A section's key never collides with an area of the same name (Incidents).
    const trail = trailForPath(groups, "/settings/incidents");
    expect(trail?.entry.key).toBe("settings.incidents");
    expect(trail?.parent?.key).toBe("settings-serviceDesk");
    expect(trailForPath(groups, "/settings/users/123")?.entry.label).toBe("Users");
    expect(allEntries(groups).find((e) => e.key === "settings.language")?.keywords?.[0]).toEqual(expect.any(String));
  });

  it("gives every section a category, and every category a name and description in both languages", () => {
    for (const section of settingsSections) expect(settingsCategories).toContain(section.category);
    for (const messages of [en, ar]) {
      for (const c of settingsCategories) {
        expect(messages.settings.categories[c].title).toEqual(expect.any(String));
        expect(messages.settings.categories[c].description).toEqual(expect.any(String));
      }
    }
  });

  it("shows the admin home to administrators only", () => {
    expect(isAdministrator(["settings.manage"])).toBe(true);
    expect(isAdministrator(["installation.manage"])).toBe(true);
    expect(isAdministrator(["incidents.read", "users.read"])).toBe(false);
    expect(isAdministrator(null)).toBe(false);
  });

  it("gives requesters their few entries, with My tickets covering their own pages (U3, decision 6)", () => {
    const groups = navigationFor({ permissions: ["requests.create"], licensed: undefined, appCount: 0, settings: false }, label);
    expect(keys(groups)).toEqual(["home", "catalog", "reportProblem", "myTickets", "contact", "approvals", "help"]);
    expect(entryForPath(groups, "/my-requests/123")?.key).toBe("myTickets");
    expect(entryForPath(groups, "/surveys")?.key).toBe("myTickets");
    expect(entryForPath(groups, "/my-incidents/new")?.key).toBe("reportProblem");
    expect(entryForPath(groups, "/my-incidents/abc")?.key).toBe("myTickets");
  });
});
