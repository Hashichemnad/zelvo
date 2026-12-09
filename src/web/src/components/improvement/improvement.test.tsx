import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import { isOverdue, recordHref, textIn, type ImprovementItem, type VoiceThemeDetail } from "@/lib/improvement";
import { DetectThemesButton, ImprovementItemActions, ImprovementSettingsForm, NewImprovementItemForm, ThemeActions } from "./Improvement";

const push = vi.fn();
const refresh = vi.fn();
vi.mock("@/i18n/navigation", () => ({
  useRouter: () => ({ push, refresh }),
  Link: ({ href, children, ...rest }: { href: string; children: React.ReactNode }) => <a href={href} {...rest}>{children}</a>,
}));

afterEach(() => {
  vi.unstubAllGlobals();
  push.mockReset();
  refresh.mockReset();
});

function withIntl(node: React.ReactNode, locale: "en" | "ar" = "en") {
  return render(
    <NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en} timeZone="Asia/Dubai">
      {node}
    </NextIntlClientProvider>,
  );
}

const ok = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { "content-type": "application/json" } });
const id = () => crypto.randomUUID();
const now = new Date().toISOString();

function detail(): VoiceThemeDetail {
  const records = ["SUG-000001", "CMP-000002", "CMP-000003"].map((number, i) => ({
    id: id(), number, type: (i === 0 ? "Suggestion" : "Complaint") as "Suggestion" | "Complaint", title: `Queue ${i}`, state: "New" as const, channel: "Portal",
    review: null, anonymous: false, createdAt: now, addedAt: now,
  }));
  return {
    theme: {
      id: id(), status: "Open", title: { en: "Waiting times", ar: "أوقات الانتظار" }, description: { en: "Long queues.", ar: null }, confidence: 80,
      recordCount: 3, complaints: 2, suggestions: 1, windowStart: now, windowEnd: now, editedByPerson: false, mergedIntoId: null, dismissReason: null,
      decidedBy: null, decidedAt: null, etag: "\"7\"", createdAt: now, updatedAt: now,
    },
    records, items: [], trend: null,
  };
}

function item(change: Partial<ImprovementItem> = {}): ImprovementItem {
  return {
    id: id(), number: "CSI-000001", title: { en: "Visitor parking", ar: "مواقف الزوار" }, description: { en: null, ar: null }, source: "Suggestion",
    status: "InProgress", nextStatuses: ["Done", "Rejected"], theme: null, owner: null, ownerGroup: null, targetDate: "2027-01-31", rejectionReason: null,
    benefitExpected: { en: null, ar: null }, benefitAchieved: { en: null, ar: null }, linkCount: 1, links: [], createdBy: null, etag: "\"3\"",
    createdAt: now, updatedAt: now, completedAt: null, ...change,
  };
}

describe("customer voice themes", () => {
  it("splits chosen records off into a new theme and sends the If-Match of the theme", async () => {
    const d = detail();
    const fetchMock = vi.fn().mockResolvedValue(ok({ ...d, theme: { ...d.theme, id: "new-theme" } }, 201));
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<ThemeActions detail={d} others={[]} csrfToken="csrf" />);

    const split = screen.getByRole("form", { name: "Split records off" });
    const submit = screen.getByRole("button", { name: "Make the new theme" });
    expect(submit).toBeDisabled();
    fireEvent.click(screen.getByRole("checkbox", { name: /CMP-000003/ }));
    fireEvent.change(split.querySelectorAll("input[lang=en]")[0]!, { target: { value: "Counter queues" } });
    fireEvent.click(submit);

    await waitFor(() => expect(push).toHaveBeenCalledWith("/improvement/themes/new-theme"));
    const [url, init] = fetchMock.mock.calls[0]!;
    expect(url).toContain(`/v1/voice-themes/${d.theme.id}/split`);
    expect((init as RequestInit).headers).toMatchObject({ "If-Match": "\"7\"" });
    expect(JSON.parse((init as RequestInit).body as string)).toEqual({ ticketIds: [d.records![2]!.id], title: { en: "Counter queues", ar: null } });
  });

  it("dismisses only with a reason and offers the register in Arabic", async () => {
    const fetchMock = vi.fn().mockResolvedValue(ok(detail()));
    vi.stubGlobal("fetch", fetchMock);
    const d = detail();
    withIntl(<ThemeActions detail={d} others={[]} csrfToken="csrf" />, "ar");

    expect(screen.getByRole("link", { name: "الإضافة إلى السجل" })).toHaveAttribute("href", `/improvement/new?themeId=${d.theme.id}`);
    const dismiss = screen.getByRole("button", { name: "استبعاد" });
    expect(dismiss).toBeDisabled();
    fireEvent.change(screen.getByRole("textbox", { name: "السبب" }), { target: { value: "تمت معالجته" } });
    fireEvent.click(dismiss);
    await waitFor(() => expect(push).toHaveBeenCalledWith("/improvement/themes"));
  });

  it("says why Look now found nothing when the AI feature is off", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(ok({ made: 0, joined: 0, skipped: "ai-off" })));
    withIntl(<DetectThemesButton csrfToken="csrf" />);
    fireEvent.click(screen.getByRole("button", { name: "Look now" }));
    expect(await screen.findByText(/AI feature for themes is not set up/)).toBeInTheDocument();
  });
});

describe("the improvement register", () => {
  it("asks for a reason before rejecting and sends the benefit achieved when done", async () => {
    const fetchMock = vi.fn().mockResolvedValue(ok(item({ status: "Done" })));
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<ImprovementItemActions item={item()} csrfToken="csrf" meId={null} />);

    expect(screen.getByRole("button", { name: "Reject" })).toBeDisabled();
    const achieved = screen.getByRole("group", { name: "Benefit achieved" });
    fireEvent.change(achieved.querySelector("textarea[lang=en]")!, { target: { value: "Twenty spaces marked." } });
    fireEvent.click(screen.getByRole("button", { name: "Mark as done" }));
    await waitFor(() => expect(refresh).toHaveBeenCalled());
    const [url, init] = fetchMock.mock.calls[0]!;
    expect(url).toContain("/transitions");
    expect(JSON.parse((init as RequestInit).body as string)).toEqual({ status: "Done", benefitAchieved: { en: "Twenty spaces marked.", ar: null } });
  });

  // Task M4: found by the e2e journey; the API refuses an empty bilingual value, so empty optional texts are left out.
  it("makes an item from a theme without a description or expected benefit", async () => {
    const created = item({ status: "Proposed" });
    const fetchMock = vi.fn().mockResolvedValue(ok(created, 201));
    vi.stubGlobal("fetch", fetchMock);
    const theme = detail().theme;
    withIntl(<NewImprovementItemForm csrfToken="csrf" theme={theme} groups={[]} />);
    fireEvent.click(screen.getByRole("button", { name: "Add to the register" }));
    await waitFor(() => expect(push).toHaveBeenCalledWith(`/improvement/${created.id}`));
    const body = JSON.parse((fetchMock.mock.calls[0]![1] as RequestInit).body as string);
    expect(body).toEqual({ title: { en: "Waiting times", ar: "أوقات الانتظار" }, themeId: theme.id });
  });

  it("saves the theme settings and the number prefix", async () => {
    const fetchMock = vi.fn().mockResolvedValue(ok({ numberPrefix: "IMP" }));
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<ImprovementSettingsForm themes={{ enabled: true, windowDays: 90, minimumRecords: 5, aiAvailable: false, aiReason: "ai-off" }} prefix="CSI" csrfToken="csrf" />);
    expect(screen.getByRole("note")).toHaveTextContent("Settings → AI");
    fireEvent.change(screen.getByRole("textbox", { name: "Number prefix" }), { target: { value: "imp" } });
    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2));
    expect(JSON.parse((fetchMock.mock.calls[1]![1] as RequestInit).body as string)).toEqual({ numberPrefix: "IMP" });
  });

  it("knows overdue items, record links and the reader's language", () => {
    expect(isOverdue({ targetDate: "2026-01-01", status: "Approved" }, "2026-02-01")).toBe(true);
    expect(isOverdue({ targetDate: "2026-01-01", status: "Done" }, "2026-02-01")).toBe(false);
    expect(recordHref({ id: "x", type: "Change" })).toBe("/changes/x");
    expect(recordHref({ id: "x", type: "Suggestion" })).toBe("/customer-voice/x");
    expect(textIn({ en: null, ar: "مواقف" }, "en")).toBe("مواقف");
  });
});
