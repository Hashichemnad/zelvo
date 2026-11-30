import { render, screen, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import type { AnchorHTMLAttributes } from "react";
import en from "../../../messages/en.json";
import type { Change } from "@/lib/changes";
import { ChangeTable } from "./ChangeTable";

vi.mock("@/i18n/navigation", () => ({
  Link: ({ href, ...rest }: AnchorHTMLAttributes<HTMLAnchorElement> & { scroll?: boolean }) => {
    const { scroll, ...props } = rest;
    void scroll;
    return <a href={href} {...props} />;
  },
  useRouter: () => ({ push: vi.fn(), refresh: vi.fn() }),
}));

const change = (): Change => ({
  id: crypto.randomUUID(), number: "CHG-000004", title: "Move the transactions system", description: null, kind: "Normal", stage: "New", state: "New",
  phase: "Planning", closure: null, template: null, riskAnswers: {}, riskScore: 12, riskLevel: "High", implementationPlan: null, testPlan: null,
  backoutPlan: null, plannedStart: null, plannedEnd: null, actualStart: null, actualEnd: null, outcome: null, reviewNotes: null, reviewedBy: null,
  reviewedAt: null, category: null, group: null, assignee: null, createdBy: null, resolutionNotes: null, approval: null, taskCount: 0, openTaskCount: 0,
  itemCount: 0, nextActions: [], etag: "\"1\"", createdAt: new Date().toISOString(), updatedAt: new Date().toISOString(), submittedAt: null,
  approvedAt: null, resolvedAt: null, closedAt: null,
});

describe("change list (task U2)", () => {
  beforeEach(() => window.localStorage.clear());

  it("links each change with its type, stage and risk, and sorts on the server keeping the filters", () => {
    const c = change();
    render(
      <NextIntlClientProvider locale="en" messages={en} timeZone="Asia/Dubai">
        <ChangeTable changes={[c]} display={{ locale: "en", calendar: "gregory", digits: "latn", timeZone: "Asia/Dubai" }} query={{ riskLevel: "High", sort: "-updated" }} />
      </NextIntlClientProvider>,
    );
    const row = screen.getByTestId("change-row-CHG-000004");
    expect(within(row).getByRole("link", { name: "CHG-000004" })).toHaveAttribute("href", `/changes/${c.id}`);
    expect(within(row).getByText("High")).toBeInTheDocument();
    expect(screen.getByTestId("sort-updated")).toHaveAttribute("href", "/changes?riskLevel=High&sort=updated");
    expect(screen.getByRole("columnheader", { name: /Last updated/ })).toHaveAttribute("aria-sort", "descending");
    expect(screen.queryByTestId("sort-risk")).not.toBeInTheDocument();
  });
});
