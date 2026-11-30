import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import { entryKey, sourceHref, textIn, type Review } from "@/lib/reviews";
import { EntryText, ReviewActions, ReviewApproval, ReviewEditor, ReviewSettingsForm, StartReviewButton } from "./Reviews";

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
const now = new Date().toISOString();
const none = { en: null, ar: null };

function review(change: Partial<Review> = {}): Review {
  return {
    review: {
      id: crypto.randomUUID(), number: "PIR-000001", title: { en: "Portal outage", ar: null }, status: "Draft", language: "en",
      incident: { id: crypto.randomUUID(), number: "INC-000010", title: "Portal down", state: "Resolved", major: true, priority: 1 },
      proposedActions: 1, openTasks: 0, createdAt: now, updatedAt: now, approvedAt: null,
    },
    summary: { en: "The portal was down.", ar: null }, impact: none, rootCause: none, lessons: none,
    timeline: [
      { ref: "e1", at: now, kind: "created", detail: null, source: { type: "ticket", id: "t", label: "INC-000010" } },
      { ref: "e2", at: now, kind: "state", detail: "Resolved", source: { type: "ticket", id: "t", label: "INC-000010" } },
    ],
    impactFacts: null, sources: { summary: ["e1"] },
    actions: [{
      id: crypto.randomUUID(), position: 1, title: { en: "Add a health check", ar: null }, description: none, kind: "Task", state: "Proposed",
      ownerGroup: null, owner: null, dueDate: null, sources: ["e1"], proposedByAi: true, task: null, ticket: null, improvementItem: null,
    }],
    problems: [], changes: [], draftedAt: null, draftedLanguages: [], createdBy: null, submittedBy: null, submittedAt: null, returnReason: null, approvedBy: null,
    mayEdit: true, mayApprove: false, mayRaise: true, etag: "\"5\"", ...change,
  };
}

describe("post-incident reviews", () => {
  it("describes timeline entries in both languages and links their sources", () => {
    const r = review();
    withIntl(<EntryText entry={r.timeline[1]!} />);
    expect(screen.getByText("State changed to Resolved")).toBeInTheDocument();
    withIntl(<EntryText entry={r.timeline[0]!} />, "ar");
    expect(screen.getByText("تم رفع البلاغ")).toBeInTheDocument();
    expect(entryKey({ ...r.timeline[0]!, kind: "assigned", detail: "none" })).toBe("unassigned");
    expect(sourceHref({ ...r.timeline[0]!, source: { type: "change", id: "c1", label: "CHG-000001" } }, "i")).toBe("/changes/c1");
    expect(textIn({ en: null, ar: "عربي" }, "en")).toBe("عربي");
  });

  it("saves the draft with If-Match and then sends it for approval", async () => {
    const r = review();
    const fetchMock = vi.fn().mockResolvedValueOnce(ok({ ...r, etag: "\"6\"" })).mockResolvedValueOnce(ok({ ...r, review: { ...r.review, status: "InApproval" } }));
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<ReviewEditor review={r} csrfToken="csrf" aiAvailable={false} />);
    expect(screen.getByText(/Drafting with AI is not set up/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole("checkbox", { name: /e1/ }));
    fireEvent.click(screen.getByRole("button", { name: "Send for approval" }));
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2));
    const [saveUrl, save] = fetchMock.mock.calls[0]!;
    expect(String(saveUrl)).toContain(`/incident-reviews/${r.review.id}`);
    expect((save.headers as Record<string, string>)["If-Match"]).toBe("\"5\"");
    expect(JSON.parse(save.body as string).timeline).toEqual([{ ref: "e1", hidden: true }]);
    const [submitUrl, submit] = fetchMock.mock.calls[1]!;
    expect(String(submitUrl)).toContain("/submit");
    expect((submit.headers as Record<string, string>)["If-Match"]).toBe("\"6\"");
    await waitFor(() => expect(refresh).toHaveBeenCalled());
  });

  it("asks the AI for a draft in either language when it is set up", async () => {
    const r = review();
    const fetchMock = vi.fn().mockResolvedValue(ok(r));
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<ReviewEditor review={r} csrfToken="csrf" aiAvailable />, "ar");
    fireEvent.click(screen.getByRole("button", { name: "إعداد مسودة بالذكاء الاصطناعي باللغة العربية" }));
    await waitFor(() => expect(fetchMock).toHaveBeenCalled());
    expect(JSON.parse(fetchMock.mock.calls[0]![1].body as string)).toEqual({ language: "ar" });
  });

  it("needs a reason to send a review back", async () => {
    const r = review({ mayApprove: true, review: { ...review().review, status: "InApproval" } });
    const fetchMock = vi.fn().mockResolvedValue(ok(r));
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<ReviewApproval review={r} csrfToken="csrf" />);
    const back = screen.getByRole("button", { name: "Send back to draft" });
    expect(back).toBeDisabled();
    fireEvent.change(screen.getByLabelText("Reason for sending it back"), { target: { value: "Add the root cause." } });
    fireEvent.click(back);
    await waitFor(() => expect(fetchMock).toHaveBeenCalled());
    expect(JSON.parse(fetchMock.mock.calls[0]![1].body as string)).toEqual({ reason: "Add the root cause." });
  });

  it("raises a task only with its owner group, after saving the group", async () => {
    const r = review();
    const fetchMock = vi.fn().mockResolvedValue(ok(r));
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<ReviewActions review={r} groups={[{ id: "g1", name: { en: "Platform team", ar: "فريق المنصة" } }]} csrfToken="csrf" />);
    const raise = screen.getByRole("button", { name: "Raise as a task" });
    expect(raise).toBeDisabled();
    fireEvent.change(screen.getByLabelText("Owner group"), { target: { value: "g1" } });
    fireEvent.click(raise);
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2));
    expect(JSON.parse(fetchMock.mock.calls[0]![1].body as string)).toMatchObject({ kind: "Task", ownerGroupId: "g1" });
    expect(String(fetchMock.mock.calls[1]![0])).toContain(`/actions/${r.actions[0]!.id}/raise`);
  });

  it("starts a review and opens it", async () => {
    const r = review();
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(ok(r, 201)));
    withIntl(<StartReviewButton incidentId={r.review.incident.id} csrfToken="csrf" />);
    fireEvent.click(screen.getByRole("button", { name: "Start the review" }));
    await waitFor(() => expect(push).toHaveBeenCalledWith(`/reviews/${r.review.id}`));
  });

  it("saves the settings", async () => {
    const fetchMock = vi.fn().mockResolvedValue(ok({ mode: "Required", selfApproval: true, numberPrefix: "PIR" }));
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<ReviewSettingsForm value={{ mode: "Offered", selfApproval: false, numberPrefix: "PIR" }} csrfToken="csrf" />);
    fireEvent.click(screen.getByRole("radio", { name: /Require a review/ }));
    fireEvent.click(screen.getByRole("checkbox", { name: /approve their own/ }));
    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    await waitFor(() => expect(fetchMock).toHaveBeenCalled());
    expect(JSON.parse(fetchMock.mock.calls[0]![1].body as string)).toEqual({ mode: "Required", selfApproval: true, numberPrefix: "PIR" });
  });
});
