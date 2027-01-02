import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import { ClientContractCard } from "@/components/clients/ClientContractCard";
import { TimeSettingsForm } from "@/components/settings/TimeSettingsForm";
import { ConfirmProvider } from "@/components/ui/useConfirm";
import { contractMonths, type RunningTimer, type TicketTime, type TimeEntry, type WorkType } from "@/lib/time";
import { TicketTimePanel } from "./TicketTimePanel";
import { Timer } from "./Timer";

const router = { push: vi.fn(), refresh: vi.fn() };
vi.mock("@/i18n/navigation", () => ({
  useRouter: () => router,
  Link: ({ href, children, ...rest }: { href: string; children: React.ReactNode }) => <a href={href} {...rest}>{children}</a>,
}));

const workTypes: WorkType[] = [
  { key: "remote-support", name: { en: "Remote support", ar: "دعم عن بُعد" }, billable: true, active: true },
  { key: "travel", name: { en: "Travel", ar: "تنقل" }, billable: false, active: true },
  { key: "old", name: { en: "Old kind", ar: "نوع قديم" }, billable: true, active: false },
];
const ticket = { id: "t1", number: "INC-000007", type: "Incident", recordType: null, title: "Printer is stuck", clientId: null };
const entry: TimeEntry = {
  id: "e1", ticket, task: null, person: { id: "u1", name: "Adam Agent" }, date: "2026-12-20", minutes: 90, billable: true, workType: "remote-support",
  workTypeName: { en: "Remote support", ar: "دعم عن بُعد" }, note: "Reset the queue", canEdit: true, createdAt: "", updatedAt: "", etag: '"7"',
};
const time: TicketTime = {
  items: [entry, { ...entry, id: "e2", person: { id: "u2", name: "Lena Lead" }, minutes: 30, billable: false, canEdit: false, note: null }],
  total: { billableMinutes: 90, nonBillableMinutes: 30, minutes: 120 }, tasks: [],
};
const display = { locale: "en", calendar: "gregory", digits: "latn", timeZone: "Asia/Dubai" } as const;
const shared = { workTypes, today: "2026-12-23", display, csrfToken: "csrf" };

const calls: { url: string; method: string; body: unknown; headers: Record<string, string> }[] = [];
let answer: () => Response;
beforeEach(() => {
  calls.length = 0;
  answer = () => new Response("{}", { status: 200, headers: { "Content-Type": "application/json" } });
  vi.stubGlobal("fetch", vi.fn(async (url: string, init?: RequestInit) => {
    calls.push({ url, method: init?.method ?? "GET", body: init?.body ? JSON.parse(String(init.body)) : undefined, headers: init?.headers as Record<string, string> });
    return answer();
  }));
});
afterEach(() => {
  vi.unstubAllGlobals();
  vi.useRealTimers();
  router.refresh.mockReset();
});
const show = (ui: React.ReactNode, locale: "en" | "ar" = "en") =>
  render(<NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en} timeZone="Asia/Dubai"><ConfirmProvider>{ui}</ConfirmProvider></NextIntlClientProvider>);
const refusal = (status: number, code: string) => () => new Response(JSON.stringify({ code }), { status, headers: { "Content-Type": "application/problem+json" } });

describe("a ticket's time (task T3)", () => {
  it("shows the total and who worked, and changes only what the person may", async () => {
    show(<TicketTimePanel ticketId="t1" time={time} {...shared} />);
    expect(screen.getByTestId("time-total")).toHaveTextContent("Total 2 h: 1 h 30 min billable, 30 min not billable.");
    const rows = screen.getAllByTestId("time-entry");
    expect(within(rows[1]!).queryByRole("button")).toBeNull();
    fireEvent.click(within(rows[0]!).getByRole("button", { name: /Change the time of Adam Agent/ }));
    const dialog = await screen.findByRole("dialog");
    fireEvent.change(within(dialog).getByLabelText("Hours"), { target: { value: "2" } });
    fireEvent.click(within(dialog).getByRole("button", { name: "Save" }));
    await waitFor(() => expect(router.refresh).toHaveBeenCalled());
    expect(calls[0]).toMatchObject({ url: "/bff/api/v1/time-entries/e1", method: "PATCH", body: { minutes: 150, workType: "remote-support" } });
    expect(calls[0]!.headers["If-Match"]).toBe('"7"');
  });

  it("logs time, billable as the kind of work says, and explains a refusal", async () => {
    show(<TicketTimePanel ticketId="t1" time={time} {...shared} />);
    const form = screen.getByTestId("time-form-add");
    fireEvent.click(within(form).getByRole("button", { name: "Log time" }));
    expect(within(form).getByRole("alert")).toHaveTextContent("at least 1 minute");
    expect(calls).toHaveLength(0);
    expect(within(form).queryByRole("option", { name: "Old kind" })).toBeNull();
    expect(within(form).getByLabelText("Billable")).toBeChecked();
    fireEvent.change(within(form).getByLabelText("Kind of work"), { target: { value: "travel" } });
    expect(within(form).getByLabelText("Billable")).not.toBeChecked();
    fireEvent.change(within(form).getByLabelText("Minutes"), { target: { value: "25" } });
    answer = refusal(409, "time-locked");
    fireEvent.click(within(form).getByRole("button", { name: "Log time" }));
    expect(await within(form).findByText("This day can no longer be changed. A team lead can correct it.")).toBeInTheDocument();
    answer = () => new Response("{}", { status: 201 });
    fireEvent.click(within(form).getByRole("button", { name: "Log time" }));
    expect(await screen.findByText("Time logged.")).toBeInTheDocument();
    expect(calls.at(-1)!.body).toEqual({ ticketId: "t1", date: "2026-12-23", minutes: 25, workType: "travel", billable: false, note: "" });
  });

  it("asks before deleting", async () => {
    answer = () => new Response(null, { status: 204 });
    show(<TicketTimePanel ticketId="t1" time={time} {...shared} />);
    fireEvent.click(screen.getByRole("button", { name: /Delete the time of Adam Agent/ }));
    expect(calls).toHaveLength(0);
    fireEvent.click(within(await screen.findByRole("dialog")).getByRole("button", { name: "Delete" }));
    expect(await screen.findByText("Deleted.")).toBeInTheDocument();
    expect(calls[0]).toMatchObject({ url: "/bff/api/v1/time-entries/e1", method: "DELETE" });
  });

  it("reads in Arabic", () => {
    show(<TicketTimePanel ticketId="t1" time={time} {...shared} display={{ ...display, locale: "ar", digits: "arab" }} />, "ar");
    expect(screen.getByTestId("time-total")).toHaveTextContent("الإجمالي ٢ س: منها ١ س ٣٠ د قابل للفوترة و٣٠ د غير قابل للفوترة.");
  });
});

describe("the timer (task T3)", () => {
  const running: RunningTimer = { ticket, task: null, startedAt: "2026-12-23T08:00:00Z" };

  it("starts on a ticket and says when another is running", async () => {
    show(<Timer ticketId="t1" timer={null} {...shared} />);
    answer = refusal(409, "timer-running");
    fireEvent.click(screen.getByTestId("timer-start"));
    expect(await screen.findByText("A timer of yours is already running.")).toBeInTheDocument();
    expect(calls[0]).toMatchObject({ url: "/bff/api/v1/me/timer", body: { ticketId: "t1" } });
  });

  it("counts from the server's start and logs what the person confirms", async () => {
    vi.useFakeTimers({ now: new Date("2026-12-23T08:42:10Z") });
    show(<Timer ticketId="t1" timer={running} {...shared} />);
    act(() => { vi.advanceTimersByTime(1000); });
    expect(screen.getByRole("timer")).toHaveTextContent("0:42:11");
    fireEvent.click(screen.getByTestId("timer-stop"));
    vi.useRealTimers();
    const form = within(await screen.findByTestId("time-form-stop"));
    expect(form.getByLabelText("Minutes")).toHaveValue(43);
    fireEvent.change(form.getByLabelText("Hours"), { target: { value: "2" } });
    fireEvent.click(form.getByRole("button", { name: "Log time" }));
    expect(form.getByRole("alert")).toHaveTextContent("not longer than the timer ran");
    fireEvent.change(form.getByLabelText("Hours"), { target: { value: "0" } });
    fireEvent.change(form.getByLabelText("Minutes"), { target: { value: "30" } });
    fireEvent.click(form.getByRole("button", { name: "Log time" }));
    expect(await screen.findByText("Time logged.")).toBeInTheDocument();
    expect(calls[0]).toMatchObject({ url: "/bff/api/v1/me/timer/stop", body: { minutes: 30, workType: "remote-support", billable: true } });
  });

  it("names the other ticket it runs on, without a way to stop it there", () => {
    show(<Timer ticketId="t2" timer={running} {...shared} />);
    expect(screen.getByRole("link", { name: "INC-000007" })).toHaveAttribute("href", "/incidents/t1");
    expect(screen.queryByTestId("timer-stop")).toBeNull();
    expect(screen.queryByTestId("timer-start")).toBeNull();
  });
});

describe("Settings → Time tracking (task T3)", () => {
  it("adds a kind of work with a key of its own, and keeps saved ones", async () => {
    show(<TimeSettingsForm initial={{ editDays: 7, workTypes }} csrfToken="csrf" />);
    fireEvent.click(screen.getByRole("button", { name: "Add a kind of work" }));
    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(await screen.findByText("Give every kind of work a name in English and in Arabic.")).toBeInTheDocument();
    const added = within(screen.getAllByTestId("work-type")[3]!);
    const [english, arabic] = added.getAllByRole("textbox");
    fireEvent.change(english!, { target: { value: "Travel" } });
    fireEvent.change(arabic!, { target: { value: "سفر" } });
    expect(added.getByRole("button", { name: "Remove Travel" })).toBeInTheDocument();
    expect(within(screen.getAllByTestId("work-type")[1]!).queryByRole("button", { name: "Remove Travel" })).toBeNull();
    answer = () => new Response(JSON.stringify(calls.at(-1)!.body), { status: 200 });
    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(await screen.findByText("Saved.")).toBeInTheDocument();
    const body = calls[0]!.body as { editDays: number; workTypes: WorkType[] };
    expect(body.workTypes.map((w) => w.key)).toEqual(["remote-support", "travel", "old", "travel-2"]);
    expect(body.workTypes[3]).toEqual({ key: "travel-2", name: { en: "Travel", ar: "سفر" }, billable: true, active: true });
  });
});

describe("a client's contracted hours (task T3)", () => {
  const months = contractMonths("2026-12-23");
  const contracts = [{ month: "2026-10", hoursPerMonth: 30, overageNote: { en: "By agreement", ar: null, missing: ["ar" as const] }, updatedAt: "" }];

  it("are set from a month on, or ended", async () => {
    show(<ClientContractCard clientId="c1" contracts={contracts} canChange months={months} display={{ locale: "en", digits: "latn" }} csrfToken="csrf" />);
    expect(screen.getByTestId("contract-row")).toHaveTextContent("Oct 2026");
    expect(screen.getByLabelText("From")).toHaveValue("2026-12");
    fireEvent.change(screen.getByLabelText("Hours a month"), { target: { value: "-1" } });
    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(screen.getByRole("alert")).toHaveTextContent("Give the hours as a number");
    expect(calls).toHaveLength(0);
    fireEvent.click(screen.getByLabelText("The contract ends with this month"));
    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    await waitFor(() => expect(router.refresh).toHaveBeenCalled());
    expect(calls[0]).toMatchObject({ url: "/bff/api/v1/clients/c1/contracts/2026-12", method: "PUT", body: { hoursPerMonth: null, overageNote: { en: "By agreement", ar: null } } });
  });

  it("are only read by others", () => {
    show(<ClientContractCard clientId="c1" contracts={contracts} canChange={false} months={months} display={{ locale: "ar", digits: "arab" }} csrfToken="csrf" />, "ar");
    expect(screen.queryByRole("button")).toBeNull();
    expect(screen.getByTestId("contract-row")).toHaveTextContent("٣٠ ساعة");
  });
});
