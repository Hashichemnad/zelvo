import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import type { AlertGroup, AlertGroupDetail, EventRule } from "@/lib/events";
import type { DateDisplayOptions } from "@/lib/format";
import { IncidentAlerts } from "./common";
import { EventConsole } from "./EventConsole";
import { EventRulesEditor, type EventRuleChoices } from "./EventRulesEditor";

vi.mock("@/i18n/navigation", () => ({
  Link: ({ href, children, ...rest }: { href: string; children: React.ReactNode }) => <a href={href} {...rest}>{children}</a>,
}));
vi.mock("@/lib/live", () => ({ useLive: () => "live" }));

afterEach(() => vi.unstubAllGlobals());

function withIntl(node: React.ReactNode, locale: "en" | "ar" = "en") {
  return render(
    <NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en} timeZone="Asia/Dubai">
      {node}
    </NextIntlClientProvider>,
  );
}

const ok = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { "content-type": "application/json" } });
const display = (locale: "en" | "ar"): DateDisplayOptions => ({ locale, calendar: "gregory", digits: "latn", timeZone: "Asia/Dubai" });

const group: AlertGroup = {
  id: "g1", title: "Disk full on db-01", severity: "Critical", state: "Open", outcome: "Incident",
  root: { id: "ci1", number: "CI-000001", name: "db-01" }, host: "db-01", rule: { id: "r1", name: { en: "Critical alerts", ar: "التنبيهات الحرجة" } },
  ticket: { id: "t1", number: "INC-000010", title: "Disk full", state: "New" }, closeOnClear: true, alertCount: 2, openCount: 2, sources: ["Prometheus"],
  items: [{ id: "ci1", number: "CI-000001", name: "db-01" }], acknowledged: null, openedAt: "2026-11-29T08:00:00Z", lastAlertAt: "2026-11-29T08:05:00Z", clearedAt: null, etag: "\"7\"",
};

const detail: AlertGroupDetail = {
  group,
  alerts: [{
    id: 1, sourceId: "s1", sourceName: "Prometheus", key: "k1", state: "Firing", severity: "Critical", severityText: "critical", summary: "Disk full on db-01", description: null,
    host: "db-01", ipAddress: null, resourceId: null, labels: {}, item: { id: "ci1", number: "CI-000001", name: "db-01" }, ciMatch: "Linked", count: 3, flapCount: 1,
    firstSeenAt: "2026-11-29T08:00:00Z", lastSeenAt: "2026-11-29T08:05:00Z", clearedAt: null, groupId: "g1", ticketId: "t1",
  }],
};

describe("Event console (task N1)", () => {
  it("lists a group in the table with its rule and incident, opens its alerts below and acknowledges it with a note and its version", async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(ok(detail))
      .mockResolvedValueOnce(ok({ ...group, state: "Acknowledged", acknowledged: { at: "2026-11-29T08:06:00Z", by: "Omar", note: "DBA on it" } }));
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<EventConsole initial={{ items: [group], page: 1, pageSize: 20, totalCount: 1 }} query="state=open" csrfToken="csrf" display={display("en")} />);
    const row = screen.getByTestId("alert-group");
    expect(within(row).getByText("Critical alerts")).toBeInTheDocument();
    expect(within(row).getByText("INC-000010")).toBeInTheDocument();
    expect(within(row).getByText("Critical")).toHaveAttribute("data-severity", "Critical");
    expect(screen.getByRole("columnheader", { name: "Alert group" })).toBeInTheDocument();
    expect(screen.getByText("One alert group.")).toBeInTheDocument();
    // No server-side sort for alert groups: no header is a sort link.
    expect(screen.queryByTestId(/^sort-/)).toBeNull();

    fireEvent.click(within(row).getByRole("button", { name: "Show alerts" }));
    const panel = await screen.findByTestId("alert-group-detail");
    expect(within(row).getByRole("button", { name: "Hide alerts" })).toHaveAttribute("aria-expanded", "true");
    await waitFor(() => expect(within(panel).getAllByTestId("alert-row")).toHaveLength(1));
    expect(within(panel).getByText("3 (flapped 1 times)")).toBeInTheDocument();

    fireEvent.click(within(panel).getByRole("button", { name: "Acknowledge" }));
    expect(within(panel).getByRole("alert")).toHaveTextContent("Write a note first.");
    fireEvent.change(within(panel).getByLabelText("Note (what is being done)"), { target: { value: "DBA on it" } });
    fireEvent.click(within(panel).getByRole("button", { name: "Acknowledge" }));
    await waitFor(() => expect(within(row).getByText("Acknowledged")).toBeInTheDocument());
    expect(within(panel).getByText(/Acknowledged by Omar/)).toBeInTheDocument();
    const [url, init] = fetchMock.mock.calls[1]!;
    expect(url).toBe("/bff/api/v1/alert-groups/g1/acknowledge");
    expect((init.headers as Record<string, string>)["If-Match"]).toBe("\"7\"");
  });

  it("opens the group named in the address at once", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(ok(detail)));
    withIntl(<EventConsole initial={{ items: [group], page: 1, pageSize: 20, totalCount: 1 }} query="" csrfToken="csrf" display={display("en")} openGroup="g1" />);
    const panel = await screen.findByTestId("alert-group-detail");
    await waitFor(() => expect(within(panel).getAllByTestId("alert-row")).toHaveLength(1));
  });

  it("reads in Arabic, right to left", () => {
    withIntl(<div dir="rtl"><EventConsole initial={{ items: [group], page: 1, pageSize: 20, totalCount: 1 }} query="" csrfToken="csrf" display={display("ar")} /></div>, "ar");
    expect(screen.getByText("حرج")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "عرض التنبيهات" })).toBeInTheDocument();
  });

  it("lists an incident's alerts on the incident page", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(ok([detail])));
    withIntl(<IncidentAlerts incidentId="t1" display={display("en")} />);
    await waitFor(() => expect(screen.getByTestId("incident-alerts")).toBeInTheDocument());
    expect(screen.getByRole("link", { name: "Alert group: Disk full on db-01" })).toHaveAttribute("href", "/events?group=g1");
  });
});

describe("Settings → Event rules (task N1)", () => {
  const choices: EventRuleChoices = { sources: [{ id: "s1", name: "Prometheus" }], classes: [], services: [], groups: [], categories: [], locations: [] };

  it("adds a rule with a severity condition that raises a fixed-priority incident and resolves it when the group clears", async () => {
    const saved: EventRule = {
      id: "r9", name: { en: "Critical", ar: "حرج" }, position: 1, active: true, match: "All", conditions: [{ field: "severity", op: "gte", value: "High" }], action: "CreateIncident",
      groupId: null, categoryId: null, locationId: null, priority: 1, recipients: [], closeOnClear: true, updatedAt: "2026-11-29T08:00:00Z", etag: "\"1\"",
    };
    const fetchMock = vi.fn().mockResolvedValue(ok(saved, 201));
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<EventRulesEditor initial={[]} choices={choices} csrfToken="csrf" />);
    fireEvent.click(screen.getByRole("button", { name: "Add an event rule" }));
    fireEvent.change(screen.getByLabelText("In English"), { target: { value: "Critical" } });
    fireEvent.change(screen.getByLabelText("In Arabic"), { target: { value: "حرج" } });
    fireEvent.click(screen.getByRole("button", { name: "Add a condition" }));
    fireEvent.change(screen.getByLabelText("Priority of the incident"), { target: { value: "1" } });
    fireEvent.click(screen.getByLabelText("Resolve the incident when every alert of the group cleared"));
    fireEvent.click(screen.getByRole("button", { name: "Save the rule" }));
    await waitFor(() => expect(screen.getByTestId("event-rule")).toHaveTextContent("Critical"));
    const body = JSON.parse(fetchMock.mock.calls[0]![1].body as string);
    expect(body).toMatchObject({ name: { en: "Critical", ar: "حرج" }, action: "CreateIncident", priority: 1, closeOnClear: true, conditions: [{ field: "severity", op: "gte", value: "High" }] });
  });
});

describe("Maintenance windows (task N2)", () => {
  it("lists a change's window in force and adds a manual window on a found configuration item", async () => {
    const { MaintenanceWindows } = await import("./MaintenanceWindows");
    const changeWindow = {
      id: null, changeId: "c1", changeNumber: "CHG-000004", title: { en: "Patch the servers", ar: "Patch the servers" }, reason: null, startsAt: "2026-11-29T08:00:00Z",
      endsAt: null, active: true, items: [{ id: "ci1", number: "CI-000001", name: "srv-web-01" }], classIds: [], etag: null,
    };
    const saved = { ...changeWindow, id: "w1", changeId: null, changeNumber: null, title: { en: "Vendor work", ar: "أعمال المورد" }, active: false, etag: "\"3\"" };
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(ok({ items: [{ id: "ci1", number: "CI-000001", name: "srv-web-01" }], page: 1, pageSize: 10, totalCount: 1 }))
      .mockResolvedValueOnce(ok(saved, 201));
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<MaintenanceWindows initial={[changeWindow]} classes={[]} canManage csrfToken="csrf" display={display("en")} />);
    expect(screen.getByText("CHG-000004")).toBeInTheDocument();
    expect(screen.getByText("In force")).toBeInTheDocument();
    expect(screen.getByText(/until it is implemented/)).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Add a maintenance window" }));
    fireEvent.change(screen.getByLabelText("In English"), { target: { value: "Vendor work" } });
    fireEvent.click(screen.getByRole("button", { name: "Save the window" }));
    expect(screen.getByRole("alert")).toHaveTextContent("The window ends after it starts.");
    fireEvent.change(screen.getByLabelText("Starts"), { target: { value: "2026-12-06T20:00" } });
    fireEvent.change(screen.getByLabelText("Ends"), { target: { value: "2026-12-06T23:00" } });
    fireEvent.change(screen.getByLabelText("Find a configuration item"), { target: { value: "srv" } });
    fireEvent.click(screen.getByRole("button", { name: "Search" }));
    fireEvent.click(await screen.findByRole("button", { name: "Add CI-000001 srv-web-01" }));
    fireEvent.click(screen.getByRole("button", { name: "Save the window" }));
    await waitFor(() => expect(screen.getAllByTestId("maintenance-window")).toHaveLength(2));
    expect(JSON.parse(fetchMock.mock.calls[1]![1].body as string)).toMatchObject({ title: { en: "Vendor work" }, configurationItemIds: ["ci1"] });
  });
});
