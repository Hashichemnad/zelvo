import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import type { DateDisplayOptions } from "@/lib/format";
import { daysBetween, type PortalOutage, type PublicStatus } from "@/lib/status-page";
import { OutageNotice } from "./OutageNotice";
import { PublicStatusPage } from "./PublicStatusPage";

vi.mock("@/i18n/navigation", () => ({
  Link: ({ href, children, ...rest }: { href: string; children: React.ReactNode }) => <a href={href} {...rest}>{children}</a>,
}));

afterEach(() => vi.unstubAllGlobals());

function withIntl(node: React.ReactNode, locale: "en" | "ar" = "en") {
  return render(
    <NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en} timeZone="Asia/Dubai">
      {node}
    </NextIntlClientProvider>,
  );
}

const display = (locale: "en" | "ar", calendar: DateDisplayOptions["calendar"] = "gregory"): DateDisplayOptions => ({ locale, calendar, digits: "latn", timeZone: "Asia/Dubai" });

const status: PublicStatus = {
  overall: "PartialOutage",
  updatedAt: "2026-11-30T08:00:00Z",
  groups: [{
    name: { en: "Customer services", ar: "خدمات المتعاملين" },
    components: [
      { id: "c1", name: { en: "Online payments", ar: "المدفوعات الإلكترونية" }, description: { en: null, ar: null }, status: "PartialOutage", days: [{ date: "2026-11-30", status: "PartialOutage" }] },
      { id: "c2", name: { en: "Permits", ar: "التصاريح" }, description: { en: null, ar: null }, status: "Operational", days: [] },
    ],
  }],
  active: [{
    id: "n1", kind: "Incident", title: { en: "Payments failing", ar: "تعذّر الدفع" }, state: "Identified", impact: "PartialOutage", componentIds: ["c1"],
    startedAt: "2026-11-30T07:00:00Z", scheduledStart: null, scheduledEnd: null, resolvedAt: null,
    updates: [{ state: "Identified", body: { en: "A fix is on its way.", ar: "الإصلاح قيد التنفيذ." }, postedAt: "2026-11-30T07:30:00Z" }],
  }],
  upcoming: [],
  history: [],
  host: null,
  historyFrom: "2026-09-02",
  historyTo: "2026-11-30",
  timeZone: "Asia/Dubai",
};

describe("public status page", () => {
  it("writes out every status and lists the incident, in Arabic", () => {
    withIntl(<PublicStatusPage status={status} locale="ar" display={display("ar")} />, "ar");
    expect(screen.getByTestId("overall-status")).toHaveTextContent("بعض الخدمات متعذّرة جزئيًا.");
    expect(screen.getAllByText("انقطاع جزئي").length).toBeGreaterThan(0);
    expect(screen.getByText("تعمل بشكل طبيعي")).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "تعذّر الدفع" })).toBeInTheDocument();
    expect(screen.getByText("الإصلاح قيد التنفيذ.")).toBeInTheDocument();
    // The 90-day history is described in words, not only by colour.
    expect(screen.getByRole("img", { name: /يوم واحد/ })).toBeInTheDocument();
    expect(screen.getByText("لا أعطال خلال آخر 90 يومًا.")).toBeInTheDocument();
  });

  it("shows dates in the Hijri calendar when asked", () => {
    withIntl(<PublicStatusPage status={status} locale="en" display={display("en", "islamic-umalqura")} />);
    expect(screen.getByText(/Last updated/)).toHaveTextContent(/AH/);
  });

  it("counts the history's days", () => {
    expect(daysBetween("2026-09-02", "2026-11-30")).toHaveLength(90);
  });
});

describe("outage notice", () => {
  const outage: PortalOutage = {
    id: "n1", kind: "Incident", title: { en: "Email delayed", ar: "تأخر البريد" }, state: "Investigating", impact: "MajorOutage",
    components: [{ en: "Email", ar: "البريد" }], startedAt: "2026-11-30T07:00:00Z", latestUpdate: { en: "We are on it.", ar: null }, canJoin: true, joinedNumber: null,
  };

  it("lets a signed-in person join the major incident", async () => {
    const fetch = vi.fn().mockResolvedValue(new Response(JSON.stringify({ ticketId: "t9", number: "INC-000042", created: true }), { status: 201, headers: { "content-type": "application/json" } }));
    vi.stubGlobal("fetch", fetch);
    withIntl(<OutageNotice outages={[outage]} csrfToken="csrf" />);
    expect(screen.getByText("We are on it.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "I am affected too" }));
    await waitFor(() => expect(screen.getByText("You get updates on INC-000042.")).toBeInTheDocument());
    expect(fetch.mock.calls[0]![0]).toContain("/v1/portal/outages/n1/affected");
  });

  it("asks visitors to sign in and narrows the list by category", async () => {
    const fetch = vi.fn().mockResolvedValue(new Response("[]", { status: 200, headers: { "content-type": "application/json" } }));
    vi.stubGlobal("fetch", fetch);
    const { rerender } = withIntl(<OutageNotice outages={[{ ...outage, canJoin: false }]} csrfToken={null} signInHref="/auth/login" />);
    expect(screen.getByRole("link", { name: "Sign in to say you are affected too" })).toHaveAttribute("href", "/auth/login");
    rerender(
      <NextIntlClientProvider locale="en" messages={en} timeZone="Asia/Dubai">
        <OutageNotice outages={[outage]} csrfToken="csrf" categoryId="cat-1" />
      </NextIntlClientProvider>,
    );
    await waitFor(() => expect(screen.queryByTestId("outage-notice")).not.toBeInTheDocument());
    expect(fetch.mock.calls.at(-1)![0]).toContain("categoryId=cat-1");
  });
});
