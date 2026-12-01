import { render, screen, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import type { AnchorHTMLAttributes } from "react";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import type { ServiceRequest } from "@/lib/catalog";
import { StaffRequestTable } from "./StaffRequestTable";

vi.mock("@/i18n/navigation", () => ({
  Link: ({ href, scroll, ...rest }: AnchorHTMLAttributes<HTMLAnchorElement> & { scroll?: boolean }) => {
    void scroll;
    return <a href={href} {...rest} />;
  },
  useRouter: () => ({ push: vi.fn(), refresh: vi.fn() }),
}));

const request = (change: Partial<ServiceRequest> = {}): ServiceRequest => ({
  id: crypto.randomUUID(), number: "REQ-000001", title: "New laptop", description: null, state: "InProgress", channel: "Portal",
  requester: { id: crypto.randomUUID(), displayName: "Mariam" }, requestedBy: null, assignee: null,
  group: { id: crypto.randomUUID(), name: { en: "Service desk", ar: "مكتب الخدمة" } },
  service: { id: crypto.randomUUID(), code: "LAPTOP", name: { en: "Laptop request", ar: "طلب حاسوب محمول" } },
  steps: [], currentStep: -1, onHoldReason: null, resolutionNotes: null, nextStates: [], awaitingApproval: false, sla: [],
  etag: "\"1\"", createdAt: new Date().toISOString(), updatedAt: new Date().toISOString(), resolvedAt: null, closedAt: null, ...change,
} as ServiceRequest);

function wrap(node: React.ReactNode, locale: "en" | "ar" = "en") {
  return render(<NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en} timeZone="Asia/Dubai">{node}</NextIntlClientProvider>);
}

describe("staff service request list (task U2)", () => {
  beforeEach(() => window.localStorage.clear());

  it("links each request, shows its service, team and state, and sorts on the server keeping the filters", () => {
    const r = request();
    wrap(<StaffRequestTable requests={[r]} display={{ locale: "en", calendar: "gregory", digits: "latn", timeZone: "Asia/Dubai" }} query={{ assignee: "me", sort: "-created" }} />);
    const row = screen.getByTestId("request-row-REQ-000001");
    expect(within(row).getByRole("link", { name: "REQ-000001" })).toHaveAttribute("href", `/requests/${r.id}`);
    expect(within(row).getByText("Laptop request")).toBeInTheDocument();
    expect(within(row).getByText("Service desk")).toBeInTheDocument();
    expect(within(row).getByText("In progress")).toBeInTheDocument();
    expect(screen.getByTestId("sort-created")).toHaveAttribute("href", "/requests?assignee=me&sort=created");
    expect(screen.getByTestId("sort-number")).toHaveAttribute("href", "/requests?assignee=me&sort=number");
    expect(screen.queryByTestId("sort-state")).not.toBeInTheDocument();
    expect(screen.getByRole("columnheader", { name: /Requested/ })).toHaveAttribute("aria-sort", "descending");
  });

  it("names its columns in Arabic", () => {
    wrap(<StaffRequestTable requests={[request()]} display={{ locale: "ar", calendar: "gregory", digits: "latn", timeZone: "Asia/Dubai" }} query={{}} />, "ar");
    expect(screen.getByRole("columnheader", { name: /مستوى الخدمة/ })).toBeInTheDocument();
    expect(screen.getByText("طلب حاسوب محمول")).toBeInTheDocument();
  });
});
