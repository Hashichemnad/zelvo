import { fireEvent, render, screen } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { useState, type ReactNode } from "react";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
vi.mock("@/i18n/navigation", () => ({
  Link: ({ href, scroll: _scroll, ...rest }: React.AnchorHTMLAttributes<HTMLAnchorElement> & { scroll?: boolean }) => <a href={`/en${href}`} {...rest} />,
}));

import { Badge, Button, ConfirmDialog, DataTable, EmptyState, Field, IconButton, Input, PageHeader, SkeletonList, Tabs, ToastProvider, useToast } from ".";

function wrap(node: ReactNode, locale: "en" | "ar" = "en") {
  return render(<NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en}><ToastProvider>{node}</ToastProvider></NextIntlClientProvider>);
}

describe("component library (UI-2)", () => {
  it("buttons are type button by default and icon buttons are named", () => {
    wrap(<><Button>Save</Button><IconButton label="Close" icon={<svg aria-hidden="true" />} /></>);
    expect(screen.getByRole("button", { name: "Save" })).toHaveAttribute("type", "button");
    expect(screen.getByRole("button", { name: "Close" })).toHaveAttribute("title", "Close");
  });

  it("fields tie their label, hint and error to the control", () => {
    wrap(<Field label="Title" hint="A short summary" error="Give a title" required>{(p) => <Input {...p} />}</Field>);
    const input = screen.getByLabelText(/Title/);
    expect(input).toHaveAttribute("aria-invalid", "true");
    expect(input).toHaveAccessibleDescription("A short summary Give a title");
    expect(input).toBeRequired();
  });

  it("tables have a caption, column headers and row headers, or the empty state", () => {
    const columns = [{ key: "n", header: "Number", cell: (r: { n: string }) => r.n }, { key: "s", header: "State", cell: () => <Badge tone="ok" dot>Resolved</Badge> }];
    const { rerender } = wrap(<DataTable caption="Incidents" columns={columns} rows={[{ n: "INC-1" }]} rowKey={(r) => r.n} />);
    expect(screen.getByRole("table", { name: "Incidents" })).toBeInTheDocument();
    expect(screen.getByRole("columnheader", { name: "State" })).toBeInTheDocument();
    expect(screen.getByRole("rowheader", { name: "INC-1" })).toBeInTheDocument();
    rerender(<NextIntlClientProvider locale="en" messages={en}><DataTable caption="Incidents" columns={columns} rows={[]} rowKey={(r) => r.n} empty={<EmptyState title="No incidents" />} /></NextIntlClientProvider>);
    expect(screen.getByTestId("empty-state")).toHaveTextContent("No incidents");
  });

  it("page headers have one level-one heading", () => {
    wrap(<PageHeader title="Incidents" eyebrow="INC-000123" description="Everything reported" actions={<Button>New</Button>} />);
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
  });

  it("loading lists say so to screen readers", () => {
    wrap(<SkeletonList label="Loading incidents" />);
    expect(screen.getByTestId("skeleton")).toHaveAttribute("role", "status");
    expect(screen.getByTestId("skeleton")).toHaveTextContent("Loading incidents");
  });

  it("tabs follow the ARIA pattern with arrow keys", () => {
    function T() {
      const [v, setV] = useState("a");
      return <Tabs label="Record" value={v} onChange={setV} items={[{ key: "a", label: "Details", content: "D" }, { key: "b", label: "History", content: "H" }]} />;
    }
    wrap(<T />);
    const details = screen.getByRole("tab", { name: "Details" });
    expect(details).toHaveAttribute("aria-selected", "true");
    fireEvent.keyDown(details, { key: "ArrowRight" });
    expect(screen.getByRole("tab", { name: "History" })).toHaveAttribute("aria-selected", "true");
    expect(screen.getByRole("tabpanel", { name: "History" })).toHaveTextContent("H");
  });

  it("confirm dialogs name themselves and put the safe choice first", () => {
    wrap(<ConfirmDialog open onOpenChange={vi.fn()} title="Discard the draft?" description="The changes are lost." confirmLabel="Discard" onConfirm={vi.fn()} danger />, "ar");
    const dialog = screen.getByRole("dialog", { name: "Discard the draft?" });
    expect(dialog).toHaveAccessibleDescription("The changes are lost.");
    expect(screen.getByRole("button", { name: "إلغاء" })).toHaveFocus();
  });

  it("toasts are read out", () => {
    function T() {
      const toast = useToast();
      return <Button onClick={() => toast.show({ tone: "ok", message: "Saved" })}>Go</Button>;
    }
    wrap(<T />);
    fireEvent.click(screen.getByRole("button", { name: "Go" }));
    expect(screen.getByRole("status")).toHaveTextContent("Saved");
  });
});
