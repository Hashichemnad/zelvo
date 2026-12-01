import { render, screen, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import type { AnchorHTMLAttributes } from "react";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import type { Problem } from "@/lib/problems";
import { ProblemTable } from "./ProblemTable";

vi.mock("@/i18n/navigation", () => ({
  Link: ({ href, ...rest }: AnchorHTMLAttributes<HTMLAnchorElement> & { scroll?: boolean }) => {
    const { scroll, ...props } = rest;
    void scroll;
    return <a href={href} {...props} />;
  },
  useRouter: () => ({ push: vi.fn(), refresh: vi.fn() }),
}));

const problem = (change: Partial<Problem> = {}): Problem => ({
  id: crypto.randomUUID(), number: "PRB-000001", title: "Portal keeps going down", description: null, stage: "KnownError", state: "InProgress", phase: "KnownError",
  priority: 2, category: null, group: null, assignee: null, createdBy: null, rootCause: null, fiveWhys: null, fishbone: null, knownError: null,
  incidentCount: 4, openIncidentCount: 2, onHoldReason: null, resolutionNotes: null, nextTargets: [], sla: [],
  etag: "\"1\"", createdAt: new Date().toISOString(), updatedAt: new Date().toISOString(), resolvedAt: null, closedAt: null, ...change,
});

function wrap(node: React.ReactNode, locale: "en" | "ar" = "en") {
  return render(<NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en} timeZone="Asia/Dubai">{node}</NextIntlClientProvider>);
}

describe("problem list (task U2)", () => {
  beforeEach(() => window.localStorage.clear());

  it("links each problem, shows its stage and priority, and sorts on the server keeping the filters", () => {
    const p = problem();
    wrap(<ProblemTable problems={[p]} display={{ locale: "en", calendar: "gregory", digits: "latn", timeZone: "Asia/Dubai" }} query={{ stage: "KnownError", sort: "number" }} />);
    const row = screen.getByTestId("problem-row-PRB-000001");
    expect(within(row).getByRole("link", { name: "PRB-000001" })).toHaveAttribute("href", `/problems/${p.id}`);
    expect(within(row).getByText("Known error")).toBeInTheDocument();
    expect(within(row).getByText("P2")).toBeInTheDocument();
    expect(screen.getByTestId("sort-number")).toHaveAttribute("href", "/problems?stage=KnownError&sort=-number");
    expect(screen.getByTestId("sort-title")).toHaveAttribute("href", "/problems?stage=KnownError&sort=title");
    expect(screen.queryByTestId("sort-stage")).not.toBeInTheDocument();
    expect(screen.getByRole("columnheader", { name: /Number/ })).toHaveAttribute("aria-sort", "ascending");
  });

  it("names its columns in Arabic", () => {
    wrap(<ProblemTable problems={[problem()]} display={{ locale: "ar", calendar: "gregory", digits: "latn", timeZone: "Asia/Dubai" }} query={{}} />, "ar");
    expect(screen.getByRole("columnheader", { name: /المرحلة/ })).toBeInTheDocument();
    expect(screen.getByText("خطأ معروف")).toBeInTheDocument();
  });
});
