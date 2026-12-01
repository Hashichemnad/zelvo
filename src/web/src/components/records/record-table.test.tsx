import { render, screen, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import type { AnchorHTMLAttributes } from "react";
import en from "../../../messages/en.json";
import type { CustomRecord } from "@/lib/records";
import { RecordTable } from "./RecordTable";

vi.mock("@/i18n/navigation", () => ({
  Link: ({ href, scroll, ...rest }: AnchorHTMLAttributes<HTMLAnchorElement> & { scroll?: boolean }) => {
    void scroll;
    return <a href={href} {...rest} />;
  },
  useRouter: () => ({ push: vi.fn(), refresh: vi.fn() }),
}));

const record = (change: Partial<CustomRecord> = {}): CustomRecord => ({
  id: crypto.randomUUID(), number: "FAC-000001", type: "facilities", typeName: { en: "Facilities request", ar: "طلب مرافق" }, title: "AC broken",
  description: null, state: "InProgress", stateOfType: { key: "scheduled", name: { en: "Scheduled", ar: "مجدول" }, category: "InProgress" }, priority: 3,
  channel: "Portal", requester: null, loggedBy: null, assignee: { id: crypto.randomUUID(), displayName: "Omar" }, group: null, category: null,
  awaitingApproval: false, onHoldReason: null, resolutionNotes: null, nextStates: [], sla: [], etag: "\"1\"",
  createdAt: new Date().toISOString(), updatedAt: new Date().toISOString(), resolvedAt: null, closedAt: null, ...change,
});

const display = { locale: "en", calendar: "gregory", digits: "latn", timeZone: "Asia/Dubai" } as const;

function wrap(node: React.ReactNode) {
  return render(<NextIntlClientProvider locale="en" messages={en} timeZone="Asia/Dubai">{node}</NextIntlClientProvider>);
}

describe("custom record list (task U2)", () => {
  beforeEach(() => window.localStorage.clear());

  it("links each record with its state of the type and sorts on the server keeping the filters", () => {
    const r = record();
    wrap(<RecordTable records={[r]} typeKey="facilities" caption="Facilities request" staff display={display} query={{ open: "true", sort: "updated" }} />);
    const row = screen.getByTestId("record-row-FAC-000001");
    expect(within(row).getByRole("link", { name: "FAC-000001" })).toHaveAttribute("href", `/records/facilities/${r.id}`);
    expect(within(row).getByText("Scheduled")).toBeInTheDocument();
    expect(within(row).getByText("Omar")).toBeInTheDocument();
    expect(screen.getByTestId("sort-updated")).toHaveAttribute("href", "/records/facilities?open=true&sort=-updated");
  });

  it("never shows the agent to requesters", () => {
    wrap(<RecordTable records={[record()]} typeKey="facilities" caption="Facilities request" staff={false} display={display} query={{}} />);
    expect(screen.queryByText("Omar")).not.toBeInTheDocument();
    expect(screen.queryByRole("columnheader", { name: /Assignee/ })).not.toBeInTheDocument();
  });
});
