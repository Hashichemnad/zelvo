import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import { recentQuarters } from "@/lib/evidence";
import { dashboardsFor, frequenciesOf } from "@/lib/reports";
import { navigationFor } from "@/lib/navigation";
import { EvidenceFilter } from "./EvidenceFilter";
import { ScheduleForm } from "./ScheduleForm";
import { newSchedule } from "./schedule-defaults";
import { VerifyAuditButton } from "./VerifyAuditButton";

const refresh = vi.fn();
vi.mock("@/i18n/navigation", () => ({ useRouter: () => ({ push: vi.fn(), refresh }) }));

afterEach(() => {
  vi.unstubAllGlobals();
  refresh.mockReset();
});

const inLanguage = (locale: "en" | "ar", children: React.ReactNode) =>
  render(<NextIntlClientProvider locale={locale} messages={locale === "en" ? en : ar}>{children}</NextIntlClientProvider>);

describe("The evidence report (task Q2)", () => {
  it("knows the quarters before a day, also over a year's end", () => {
    const quarters = recentQuarters("2027-01-02", 3);
    expect(quarters.map((q) => `${q.quarter}/${q.year} ${q.from} ${q.to}`)).toEqual(["1/2027 2027-01-01 2027-03-31", "4/2026 2026-10-01 2026-12-31", "3/2026 2026-07-01 2026-09-30"]);
  });

  it("is offered to those who may read it, and alone to somebody who reads no records", () => {
    expect(dashboardsFor({ mode: "All" }).map((d) => d.kind)).not.toContain("Evidence");
    expect(dashboardsFor({ mode: "All", canReadEvidence: true }).map((d) => d.kind)).toContain("Evidence");
    expect(dashboardsFor({ mode: "Own", types: [], canReadEvidence: true }).map((d) => d.kind)).toEqual(["Evidence"]);
    const keys = (permissions: string[]) => navigationFor({ permissions, licensed: undefined, appCount: 0, settings: false }, (k) => k).flatMap((g) => g.entries.map((e) => e.key));
    expect(keys(["evidence.read"])).toContain("evidence");
    expect(keys(["incidents.read"])).not.toContain("evidence");
  });

  it("filters by quarter, keeping other dates as a choice, in both languages", () => {
    const quarters = recentQuarters("2027-01-02");
    const { container } = inLanguage("en", <EvidenceFilter from="2026-12-01" to="2026-12-31" client="" quarters={quarters} display={{ locale: "en", calendar: "gregory", digits: "latn" }} />);
    const select = screen.getByLabelText("Quarter");
    expect(select).toHaveDisplayValue(/^Other dates: /);
    fireEvent.change(select, { target: { value: "2026-07-01/2026-09-30" } });
    expect(select).toHaveDisplayValue("Quarter 3, 2026");
    expect(container.querySelector<HTMLInputElement>('input[name="from"]')!.value).toBe("2026-07-01");
    expect(container.querySelector<HTMLInputElement>('input[name="to"]')!.value).toBe("2026-09-30");
    inLanguage("ar", <EvidenceFilter from="2026-10-01" to="2026-12-31" client="" quarters={quarters} display={{ locale: "ar", calendar: "gregory", digits: "arab" }} />);
    expect(screen.getByLabelText("الربع")).toHaveDisplayValue("الربع ٤، ٢٠٢٦");
  });

  it("verifies the audit log and shows the page again; a failure is said", async () => {
    const fetchMock = vi.fn().mockResolvedValueOnce(new Response(JSON.stringify({ valid: true }), { status: 200 })).mockResolvedValueOnce(new Response("{}", { status: 503 }));
    vi.stubGlobal("fetch", fetchMock);
    inLanguage("en", <VerifyAuditButton />);
    fireEvent.click(screen.getByRole("button", { name: "Verify the audit log" }));
    await waitFor(() => expect(refresh).toHaveBeenCalledTimes(1));
    expect(String(fetchMock.mock.calls[0]![0])).toBe("/bff/api/v1/audit/verification");
    fireEvent.click(await screen.findByRole("button", { name: "Verify the audit log" }));
    expect(await screen.findByText("The audit log could not be verified. Try again.")).toBeInTheDocument();
    expect(refresh).toHaveBeenCalledTimes(1);
  });

  it("is scheduled every quarter, without record types", async () => {
    expect(frequenciesOf("Evidence")).toEqual(["Monthly", "Quarterly"]);
    const fetchMock = vi.fn().mockResolvedValue(new Response(JSON.stringify({ id: "s1" }), { status: 201 }));
    vi.stubGlobal("fetch", fetchMock);
    inLanguage("en", <ScheduleForm initial={newSchedule({ id: "u1", name: "Aisha Auditor" }, "Evidence")} kinds={["Overview", "Evidence"]} types={["Incident", "Complaint"]} groups={[]} canChooseRecipients={false} csrfToken="csrf-1" />);
    expect(screen.getByLabelText("How often")).toHaveValue("Quarterly");
    expect(screen.queryByText("Record types")).toBeNull();
    fireEvent.change(screen.getByLabelText("Name"), { target: { value: "ISO pack" } });
    fireEvent.change(screen.getByLabelText("Day of the month"), { target: { value: "5" } });
    fireEvent.click(screen.getByRole("button", { name: "Schedule the report" }));
    await waitFor(() => expect(fetchMock).toHaveBeenCalled());
    expect(JSON.parse((fetchMock.mock.calls[0]![1] as RequestInit).body as string)).toMatchObject({ report: "Evidence", frequency: "Quarterly", dayOfMonth: 5, types: [] });
  });

  it("words the same sections, figures, kinds, states and decisions in both languages", () => {
    const shape = (value: unknown): unknown => (typeof value === "object" && value !== null ? Object.fromEntries(Object.entries(value).map(([k, v]) => [k, shape(v)])) : typeof value);
    expect(shape(ar.reports.evidence)).toEqual(shape(en.reports.evidence));
  });
});
