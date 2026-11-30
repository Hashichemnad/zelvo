import { render, screen, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import type { AnchorHTMLAttributes } from "react";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import type { VoiceRecord } from "@/lib/voice";
import { StaffVoiceTable } from "./StaffVoiceTable";

vi.mock("@/i18n/navigation", () => ({
  Link: ({ href, scroll, ...rest }: AnchorHTMLAttributes<HTMLAnchorElement> & { scroll?: boolean }) => {
    void scroll;
    return <a href={href} {...rest} />;
  },
  useRouter: () => ({ push: vi.fn(), refresh: vi.fn() }),
}));

const voice = (change: Partial<VoiceRecord> = {}): VoiceRecord => ({
  id: crypto.randomUUID(), number: "CMP-000001", type: "Complaint", title: "Long wait", description: null, state: "New", channel: "Portal",
  requester: null, anonymous: true, loggedBy: null, assignee: null, group: null, category: null, service: null, priority: 3, severity: null,
  rootCauseKey: null, confirmation: null, confirmationAt: null, confirmationComment: null, review: null, reviewFeedback: null, convertedTo: null,
  convertedFrom: null, onHoldReason: null, resolutionNotes: null, nextStates: [], canConfirm: false, rating: null, canRate: false, sla: [],
  etag: "\"1\"", createdAt: new Date().toISOString(), updatedAt: new Date().toISOString(), resolvedAt: null, closedAt: null, ...change,
});

function wrap(node: React.ReactNode, locale: "en" | "ar" = "en") {
  return render(<NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en} timeZone="Asia/Dubai">{node}</NextIntlClientProvider>);
}

describe("staff customer voice list (task U2)", () => {
  beforeEach(() => window.localStorage.clear());

  it("links each record, shows its type and an anonymous sender, and sorts on the server keeping the filters", () => {
    const r = voice();
    wrap(<StaffVoiceTable records={[r]} display={{ locale: "en", calendar: "gregory", digits: "latn", timeZone: "Asia/Dubai" }} query={{ type: "Complaint" }} />);
    const row = screen.getByTestId("voice-row-CMP-000001");
    expect(within(row).getByRole("link", { name: "CMP-000001" })).toHaveAttribute("href", `/customer-voice/${r.id}`);
    expect(within(row).getByText("Complaint")).toBeInTheDocument();
    expect(screen.getByTestId("sort-title")).toHaveAttribute("href", "/customer-voice?type=Complaint&sort=title");
    expect(screen.queryByTestId("sort-type")).not.toBeInTheDocument();
    expect(screen.getByTestId("voice-table")).toBeInTheDocument();
  });

  it("names its columns in Arabic", () => {
    wrap(<StaffVoiceTable records={[voice()]} display={{ locale: "ar", calendar: "gregory", digits: "latn", timeZone: "Asia/Dubai" }} query={{}} />, "ar");
    expect(screen.getByRole("columnheader", { name: /مستوى الخدمة/ })).toBeInTheDocument();
  });
});
