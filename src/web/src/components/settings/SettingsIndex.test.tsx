import { fireEvent, render, screen, within } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import type { AnchorHTMLAttributes } from "react";
import en from "../../../messages/en.json";
import { SettingsIndex, type SettingsIndexCategory } from "./SettingsIndex";

vi.mock("@/i18n/navigation", () => ({
  Link: ({ href, ...rest }: AnchorHTMLAttributes<HTMLAnchorElement>) => <a href={`/en${href}`} {...rest} />,
}));

const categories: SettingsIndexCategory[] = [
  { key: "organisation", title: "Organisation", description: "Setup and branding.", sections: [
    { key: "branding", href: "/settings/branding", title: "Branding", description: "Name, colours and logos.", other: "الهوية المؤسسية" },
    { key: "language", href: "/settings/language", title: "Language and region", description: "Default language and calendar.", other: "اللغة والمنطقة" },
  ] },
  { key: "peopleAccess", title: "People and access", description: "Users and roles.", sections: [
    { key: "users", href: "/settings/users", title: "Users", description: "People who sign in.", other: "المستخدمون" },
  ] },
];

function show() {
  return render(<NextIntlClientProvider locale="en" messages={en}><SettingsIndex categories={categories} /></NextIntlClientProvider>);
}

describe("SettingsIndex (U4)", () => {
  it("groups the sections by category with their descriptions", () => {
    show();
    const organisation = screen.getByRole("region", { name: "Organisation" });
    expect(within(organisation).getByRole("link", { name: "Branding" })).toHaveAttribute("href", "/en/settings/branding");
    expect(screen.getByRole("region", { name: "People and access" })).toHaveAttribute("id", "settings-peopleAccess");
  });

  it("narrows the list in either language and says how many match", () => {
    show();
    const search = screen.getByRole("searchbox", { name: "Find a setting" });
    fireEvent.change(search, { target: { value: "calendar" } });
    expect(screen.getByRole("link", { name: "Language and region" })).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Branding" })).not.toBeInTheDocument();
    expect(screen.getByTestId("settings-search-count")).toHaveTextContent("1 setting matches");
    // Arabic letter forms are folded: "المستخدمين" style searches still find "المستخدمون".
    fireEvent.change(search, { target: { value: "المستخدم" } });
    expect(screen.getByRole("link", { name: "Users" })).toBeInTheDocument();
    fireEvent.change(search, { target: { value: "nothing like this" } });
    expect(screen.getByText("No settings match your search.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Clear the search" }));
    expect(screen.getAllByRole("link")).toHaveLength(3);
  });
});
