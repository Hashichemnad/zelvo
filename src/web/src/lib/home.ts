/**
 * Which home pages a person has (UI-4, decision 7 of the UI redesign plan): the home follows the
 * person's highest role (administrator, team lead, agent, requester), with a switch to the other
 * homes their roles allow; visitors always get the portal home. Task U4 adds the administrator's home.
 */
import type { CurrentUser } from "./api";
import { isAdministrator } from "./navigation";

export type HomeKind = "admin" | "client" | "lead" | "agent" | "portal";

export const homeKinds: HomeKind[] = ["admin", "client", "lead", "agent", "portal"];

/** The homes a signed-in person may open, highest first; the portal is always last. A client's administrator has their client's home (task T2). */
export function homesFor(user: Pick<CurrentUser, "permissions" | "roles" | "groups" | "clientId"> | null): HomeKind[] {
  if (!user) return ["portal"];
  const has = (p: string) => user.permissions.includes(p);
  const works = has("incidents.read") || has("requests.read");
  const leads = user.roles.some((r) => r.key === "team-lead") || (user.groups ?? []).some((g) => g.isLead);
  const homes: HomeKind[] = [];
  if (isAdministrator(user.permissions)) homes.push("admin");
  if (user.clientId && has("reports.all")) homes.push("client");
  if (works && leads) homes.push("lead");
  if (works) homes.push("agent");
  homes.push("portal");
  return homes;
}

/** The home to show: the one asked for (`?home=`) when the person has it, else their first. */
export function chooseHome(homes: HomeKind[], asked: unknown): HomeKind {
  return typeof asked === "string" && (homes as string[]).includes(asked) ? (asked as HomeKind) : homes[0]!;
}
