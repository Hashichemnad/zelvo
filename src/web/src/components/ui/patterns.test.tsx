import { act, fireEvent, render, screen, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import type { AnchorHTMLAttributes, ReactNode } from "react";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import { activeCount, listHref, readListQuery } from "@/lib/list-query";
import { PaneSeparator } from "@/components/workspace/PaneSeparator";
import { DataTable, FilterPanel, FilterSelect, Pagination, RecordHeader, RecordLayout, RecordTabs, sortState } from ".";

vi.mock("@/i18n/navigation", () => ({
  Link: ({ href, scroll: _scroll, ...rest }: AnchorHTMLAttributes<HTMLAnchorElement> & { scroll?: boolean }) => <a href={`/en${href}`} {...rest} />,
}));

function wrap(node: ReactNode, locale: "en" | "ar" = "en") {
  return render(<NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en}>{node}</NextIntlClientProvider>);
}

type Row = { n: string; t: string };
const rows: Row[] = [{ n: "INC-1", t: "Printer" }, { n: "INC-2", t: "Email" }];
const columns = [
  { key: "number", header: "Number", label: "Number", sortKey: "number", cell: (r: Row) => r.n },
  { key: "title", header: "Title", label: "Title", sortKey: "title", cell: (r: Row) => r.t },
  { key: "group", header: "Group", label: "Group", cell: () => "Desk" },
];

describe("list pattern (task U2)", () => {
  beforeEach(() => window.localStorage.clear());

  it("reads only known short query values and builds list addresses", () => {
    const query = readListQuery({ state: "New", sort: "-number", page: "3", evil: "x", long: "y".repeat(200) }, ["state", "sort", "page", "long"]);
    expect(query).toEqual({ state: "New", sort: "-number", page: "3" });
    expect(listHref("/incidents", query, { sort: "title" })).toBe("/incidents?state=New&sort=title");
    expect(listHref("/incidents", query, { page: "4" })).toBe("/incidents?state=New&sort=-number&page=4");
    expect(listHref("/incidents", {}, {})).toBe("/incidents");
    expect(activeCount(query, ["state", "open"])).toBe(1);
  });

  it("sortable headers are links with aria-sort, toggling the sorted column", () => {
    expect(sortState("-number", "number")).toBe("descending");
    wrap(<DataTable caption="Incidents" columns={columns} rows={rows} rowKey={(r) => r.n}
      sort={{ current: "number", href: (v) => `/incidents?sort=${v}`, label: () => ", change the order" }} />);
    const headers = screen.getAllByRole("columnheader");
    expect(headers[0]).toHaveAttribute("aria-sort", "ascending");
    expect(headers[1]).toHaveAttribute("aria-sort", "none");
    expect(headers[2]).not.toHaveAttribute("aria-sort");
    expect(within(headers[0]!).getByRole("link")).toHaveAttribute("href", "/en/incidents?sort=-number");
    expect(within(headers[1]!).getByRole("link")).toHaveAttribute("href", "/en/incidents?sort=title");
  });

  it("the column chooser hides columns by a style rule and remembers them on the device", async () => {
    const { container, unmount } = wrap(<DataTable id="incidents" caption="Incidents" columns={columns} rows={rows} rowKey={(r) => r.n} />);
    const trigger = screen.getByTestId("column-choice");
    // Radix opens on pointer down.
    fireEvent.pointerDown(trigger, { button: 0, pointerType: "mouse" });
    const group = await screen.findByTestId("column-group");
    expect(screen.queryByTestId("column-number")).toBeNull();
    fireEvent.click(group);
    expect(container.querySelector("style")?.textContent).toBe('[data-table="incidents"] [data-col="group"]{display:none}');
    expect(JSON.parse(window.localStorage.getItem("zelvo.columns.incidents")!)).toEqual(["group"]);
    unmount();
    // A later visit starts with the same choice.
    const again = wrap(<DataTable id="incidents" caption="Incidents" columns={columns} rows={rows} rowKey={(r) => r.n} />);
    expect(again.container.querySelector("style")?.textContent).toContain('[data-col="group"]');
    expect(screen.getByTestId("column-choice")).toHaveTextContent("1 hidden");
  });

  it("the filter panel is a named GET form with the count in use, the kept sort and a clear link", () => {
    wrap(
      <FilterPanel label="Filter the incidents" active={2} clearHref="/incidents?sort=title" keep={{ sort: "title" }}>
        <FilterSelect label="State" name="state" value="New"><option value="">Any</option><option value="New">New</option></FilterSelect>
      </FilterPanel>,
    );
    const form = screen.getByRole("form", { name: "Filter the incidents" });
    expect(form).toHaveAttribute("method", "get");
    expect(screen.getByText("2 in use")).toBeInTheDocument();
    expect(form.querySelector('input[type="hidden"][name="sort"]')).toHaveValue("title");
    expect(screen.getByLabelText("State")).toHaveValue("New");
    expect(screen.getByRole("link", { name: "Clear filters" })).toHaveAttribute("href", "/en/incidents?sort=title");
  });

  it("pagination names its pages in Arabic and links both ways", () => {
    wrap(<Pagination page={2} pageSize={25} totalCount={80} href={(n) => `/incidents?page=${n}`} />, "ar");
    const nav = screen.getByRole("navigation", { name: "الصفحات" });
    expect(within(nav).getByRole("link", { name: /السابق/ })).toHaveAttribute("href", "/en/incidents?page=1");
    expect(within(nav).getByRole("link", { name: /التالي/ })).toHaveAttribute("href", "/en/incidents?page=3");
    expect(nav).toHaveTextContent("الصفحة 2 من 4");
  });
});

describe("record page pattern (task U2)", () => {
  it("has one h1 with the number, chips, actions and a labelled side panel", () => {
    wrap(
      <>
        <RecordHeader backHref="/incidents" backLabel="All incidents" number="INC-000123" title="Printer jams" chips={<span>New</span>} actions={<button type="button">PDF</button>} />
        <RecordLayout main={<p>Main</p>} side={<p>Customer</p>} sideLabel="About this record" />
      </>,
    );
    expect(screen.getByRole("heading", { level: 1, name: "Printer jams" })).toBeInTheDocument();
    expect(screen.getByTestId("record-number")).toHaveTextContent("INC-000123");
    expect(screen.getByRole("link", { name: "All incidents" })).toHaveAttribute("href", "/en/incidents");
    expect(screen.getByRole("complementary", { name: "About this record" })).toHaveTextContent("Customer");
  });

  it("tabs open from the address's fragment and write the open tab back to it", () => {
    window.history.replaceState(null, "", "/en/incidents/1#tab-history");
    wrap(<RecordTabs label="Record sections" tabs={[
      { key: "details", label: "Details", content: <p>Facts</p> },
      { key: "conversation", label: "Conversation", count: 3, content: <p>Replies</p> },
      { key: "history", label: "History", content: <p>Changes</p> },
    ]} />);
    expect(screen.getByRole("tab", { name: "History" })).toHaveAttribute("aria-selected", "true");
    expect(screen.getByText("Facts").closest("[role=tabpanel]")).toHaveAttribute("hidden");
    expect(screen.getByRole("tab", { name: /Conversation/ })).toHaveTextContent("3");
    fireEvent.click(screen.getByRole("tab", { name: "Details" }));
    expect(window.location.hash).toBe("#tab-details");
    expect(screen.getByText("Facts")).toBeVisible();
  });
});

describe("workspace pane separator (task U2)", () => {
  it("is a focusable separator whose arrow keys follow the reading direction", () => {
    const changes: number[] = [];
    const { rerender } = render(<div dir="ltr"><PaneSeparator label="Width of the incident list" width={320} min={240} max={560} onChange={(w) => changes.push(w)} side="start" /></div>);
    const separator = screen.getByRole("separator", { name: "Width of the incident list" });
    expect(separator).toHaveAttribute("aria-valuenow", "320");
    expect(separator).toHaveAttribute("tabindex", "0");
    fireEvent.keyDown(separator, { key: "ArrowRight" });
    fireEvent.keyDown(separator, { key: "Home" });
    rerender(<div dir="rtl" style={{ direction: "rtl" }}><PaneSeparator label="Width of the incident list" width={320} min={240} max={560} onChange={(w) => changes.push(w)} side="start" /></div>);
    act(() => { fireEvent.keyDown(screen.getByRole("separator"), { key: "ArrowLeft" }); });
    expect(changes).toEqual([336, 240, 336]);
  });
});
