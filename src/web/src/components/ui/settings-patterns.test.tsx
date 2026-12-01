import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import { useState, type ReactNode } from "react";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import { ApiError } from "@/lib/client-api";
import { ProblemsSummary, problemsFrom } from "./ProblemsSummary";
import { SaveBar } from "./SaveBar";
import { ConfirmProvider, useConfirm } from "./useConfirm";

function wrap(node: ReactNode, locale: "en" | "ar" = "en") {
  return render(<NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en}><ConfirmProvider>{node}</ConfirmProvider></NextIntlClientProvider>);
}

describe("settings patterns (U4)", () => {
  it("the save bar says when there are unsaved changes and offers to discard them", () => {
    const discard = vi.fn();
    const { rerender } = wrap(<form><SaveBar dirty onDiscard={discard} /></form>);
    expect(screen.getByRole("status")).toHaveTextContent("You have unsaved changes.");
    expect(screen.getByRole("button", { name: "Save" })).toHaveAttribute("type", "submit");
    fireEvent.click(screen.getByRole("button", { name: "Discard changes" }));
    expect(discard).toHaveBeenCalled();
    rerender(<NextIntlClientProvider locale="en" messages={en}><form><SaveBar dirty={false} busy status="Saved." statusTone="ok" /></form></NextIntlClientProvider>);
    expect(screen.getByRole("status")).toHaveTextContent("Saved.");
    expect(screen.queryByRole("button", { name: "Discard changes" })).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Saving…" })).toBeDisabled();
  });

  it("a refused save lists each problem from the API, marked as English, and takes focus", () => {
    const error = new ApiError("refused", 400, "validation-failed", { errors: { Name: ["The Name field is required."], Prefix: ["Too long.", "Letters only."] } });
    const problems = problemsFrom(error);
    expect(problems).toHaveLength(3);
    expect(problemsFrom(new Error("x"))).toEqual([]);
    wrap(<ProblemsSummary problems={[{ ...problems[0]!, href: "#name" }, ...problems.slice(1)]} />, "ar");
    const box = screen.getByRole("alert");
    expect(box).toHaveFocus();
    expect(box).toHaveTextContent("يرجى معالجة هذه المشكلات الـ3 والحفظ مرة أخرى");
    expect(screen.getByRole("link", { name: "Name" })).toHaveAttribute("href", "#name");
    expect(screen.getByText("Too long.")).toHaveAttribute("lang", "en");
  });

  it("asks in Zelvo's dialog before a destructive action; the safe choice has focus", async () => {
    const done = vi.fn();
    function Remove() {
      const confirm = useConfirm();
      const [state, setState] = useState("");
      return <><button type="button" onClick={async () => { const yes = await confirm({ title: "Delete Finance" }); setState(yes ? "yes" : "no"); if (yes) done(); }}>Delete Finance</button><p>{state}</p></>;
    }
    wrap(<Remove />);
    fireEvent.click(screen.getByRole("button", { name: "Delete Finance" }));
    const dialog = await screen.findByRole("dialog", { name: "Delete Finance" });
    expect(dialog).toHaveAccessibleDescription("This cannot be undone.");
    expect(screen.getByRole("button", { name: "Cancel" })).toHaveFocus();
    fireEvent.click(screen.getByRole("button", { name: "Cancel" }));
    await waitFor(() => expect(screen.getByText("no")).toBeInTheDocument());
    expect(done).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole("button", { name: "Delete Finance" }));
    const again = await screen.findByRole("dialog");
    fireEvent.click(Array.from(again.querySelectorAll("button")).find((b) => b.textContent === "Delete Finance")!);
    await waitFor(() => expect(done).toHaveBeenCalled());
  });
});

describe("save bar tones (U4)", () => {
  it("says there are unsaved changes before anything was saved", () => {
    wrap(<form><SaveBar dirty statusTone="muted" status={null} /></form>);
    expect(screen.getByRole("status")).toHaveTextContent("You have unsaved changes.");
  });
});
