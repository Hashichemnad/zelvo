import { render, screen, waitFor } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import type { AnchorHTMLAttributes, ReactNode } from "react";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import { VerifyIdentity, verifyTokenKey } from "./VerifyIdentity";

vi.mock("@/i18n/navigation", () => ({
  usePathname: () => "/assistant/verify",
  useRouter: () => ({ push: vi.fn() }),
  Link: ({ href, ...rest }: AnchorHTMLAttributes<HTMLAnchorElement>) => <a href={`/en${href}`} {...rest} />,
}));

function renderIn(locale: "en" | "ar", node: ReactNode) {
  return render(
    <NextIntlClientProvider locale={locale} messages={locale === "en" ? en : ar} timeZone="Asia/Dubai">
      {node}
    </NextIntlClientProvider>,
  );
}

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
// Built at run time, never a secret-looking literal.
const token = () => `${crypto.randomUUID().replaceAll("-", "")}.${crypto.randomUUID()}`;

describe("VerifyIdentity (task M4)", () => {
  afterEach(() => {
    window.sessionStorage.clear();
    window.history.replaceState(null, "", "/");
    vi.unstubAllGlobals();
  });

  it("keeps the link's token while a visitor signs in, and removes it from the address", async () => {
    const value = token();
    window.history.replaceState(null, "", `/en/assistant/verify#${value}`);
    renderIn("en", <VerifyIdentity signedIn={false} csrfToken="" signInHref="/auth/login?locale=en" />);
    expect(screen.getByTestId("verify-sign-in")).toHaveAttribute("href", "/auth/login?locale=en");
    await waitFor(() => expect(window.sessionStorage.getItem(verifyTokenKey)).toBe(value));
    expect(window.location.hash).toBe("");
  });

  it("sends the kept token once when signed in and says the identity is confirmed", async () => {
    const value = token();
    window.sessionStorage.setItem(verifyTokenKey, value);
    const fetchMock = vi.fn().mockResolvedValue(json({ proven: true }));
    vi.stubGlobal("fetch", fetchMock);
    renderIn("ar", <VerifyIdentity signedIn csrfToken="csrf" signInHref="/auth/login" />);
    await waitFor(() => expect(screen.getByTestId("verify-outcome")).toHaveAttribute("data-outcome", "proven"));
    expect(screen.getByTestId("verify-outcome")).toHaveTextContent(ar.channels.verify.proven);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect(url).toBe("/bff/api/v1/assistant/verify");
    expect(JSON.parse(init.body as string)).toEqual({ token: value });
    expect(window.sessionStorage.getItem(verifyTokenKey)).toBeNull();
  });

  it("explains a link sent to someone else", async () => {
    window.sessionStorage.setItem(verifyTokenKey, token());
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(json({ code: "link-other-person", title: "Forbidden" }, 403)));
    renderIn("en", <VerifyIdentity signedIn csrfToken="csrf" signInHref="/auth/login" />);
    await waitFor(() => expect(screen.getByTestId("verify-outcome")).toHaveAttribute("data-outcome", "other-person"));
    expect(screen.getByRole("alert")).toHaveTextContent(en.channels.verify.otherPerson);
  });

  it("asks for the link when the page is opened without one", async () => {
    renderIn("en", <VerifyIdentity signedIn csrfToken="csrf" signInHref="/auth/login" />);
    await waitFor(() => expect(screen.getByTestId("verify-outcome")).toHaveAttribute("data-outcome", "no-link"));
  });
});
