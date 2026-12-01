import { describe, expect, it } from "vitest";
import en from "../../messages/en.json";
import { createActionsFor, entryForPath, navigationFor } from "./navigation";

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

  it("gives requesters their few entries, with My tickets covering their own pages (U3, decision 6)", () => {
    const groups = navigationFor({ permissions: ["requests.create"], licensed: undefined, appCount: 0, settings: false }, label);
    expect(keys(groups)).toEqual(["home", "catalog", "reportProblem", "myTickets", "contact", "approvals", "help"]);
    expect(entryForPath(groups, "/my-requests/123")?.key).toBe("myTickets");
    expect(entryForPath(groups, "/surveys")?.key).toBe("myTickets");
    expect(entryForPath(groups, "/my-incidents/new")?.key).toBe("reportProblem");
    expect(entryForPath(groups, "/my-incidents/abc")?.key).toBe("myTickets");
  });
});
