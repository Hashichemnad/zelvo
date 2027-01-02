import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import ar from "../../../../messages/ar.json";
import en from "../../../../messages/en.json";
import { textOf, type LibraryInstall, type LibraryPreview } from "@/lib/library";
import { DataListLookup } from "@/components/apps/DataListLookup";
import { PackageRunbooks } from "./PackageRunbooks";
import { LibraryApproval, LibraryConfiguration, LibraryImport } from "./Library";

const push = vi.fn();
const refresh = vi.fn();
vi.mock("@/i18n/navigation", () => ({
  useRouter: () => ({ push, refresh }),
  Link: ({ href, children, ...rest }: { href: string; children: React.ReactNode }) => <a href={href} {...rest}>{children}</a>,
}));

afterEach(() => {
  vi.unstubAllGlobals();
  push.mockReset();
  refresh.mockReset();
});

function withIntl(node: React.ReactNode, locale: "en" | "ar" = "en") {
  return render(<NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en} timeZone="Asia/Dubai">{node}</NextIntlClientProvider>);
}

const ok = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { "content-type": "application/json" } });
const now = new Date().toISOString();
const summary = { id: "p1", key: "jira", version: "1.1.0", name: { en: "Jira", ar: "جيرا" }, description: { en: null, ar: null }, publisher: "Zelvo", status: "Pending" as const, fileName: null, sha256: "ab", importedAt: now };
const declaration = {
  permissions: [], reads: [], writes: [], hosts: ["*.atlassian.net"], scripts: [], actions: ["jira/create-issue"], runbooks: [],
  secrets: [{ key: "apiToken", name: { en: "Jira API token", ar: "رمز جيرا" }, description: null }],
  settings: [{ key: "siteUrl", name: { en: "Jira site address", ar: "عنوان موقع جيرا" }, description: null, kind: "url" as const, required: true }],
};

describe("integration library", () => {
  it("says why a package was refused, with its problems", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(new Response(JSON.stringify({ code: "package-invalid", problems: [{ path: "connectors.0.credential", code: "secret-not-declared", message: "Not declared." }] }), { status: 422 })));
    withIntl(<LibraryImport state={{ installed: [], pending: [], inbox: [], maxBytes: 10 }} csrfToken="csrf" />);
    const input = screen.getByTestId("library-file") as HTMLInputElement;
    fireEvent.change(input, { target: { files: [new File(["x"], "jira.connector")] } });
    fireEvent.click(screen.getByRole("button", { name: "Upload and check" }));
    expect(await screen.findByText(/needs more than it declares/)).toBeInTheDocument();
    expect(screen.getByText("Not declared.")).toBeInTheDocument();
  });

  it("sends keep or replace for what exists when approving", async () => {
    const preview: LibraryPreview = {
      package: summary, declaration, installedVersion: "1.0.0", more: null, connectors: [], scripts: [], runbooks: [], problems: [],
      items: [{ choice: "connector:jira", kind: "Connector", key: "jira", name: { en: "Jira", ar: null }, exists: true, existing: "installed" }],
    };
    const fetchMock = vi.fn().mockResolvedValue(ok({ key: "jira" }));
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<LibraryApproval preview={preview} csrfToken="csrf" />);
    fireEvent.click(screen.getByRole("radio", { name: "Keep" }));
    fireEvent.click(screen.getByRole("button", { name: "Approve and install" }));
    await waitFor(() => expect(push).toHaveBeenCalledWith("/settings/integrations/library/jira"));
    expect(JSON.parse(fetchMock.mock.calls[0]![1].body as string)).toEqual({ choices: { "connector:jira": "keep" } });
  });

  it.each([["en", "Restart a service", "Medium risk", /approval of a second person/, /Your own address, entered in: Address/], ["ar", "إعادة تشغيل خدمة", "مخاطر متوسطة", /اعتماد شخص آخر/, /عنوان لديكم يُدخَل في: العنوان/]] as const)(
    "shows what a package's runbooks do, as drafts someone else approves (%s)", (locale, name, risk, help, own) => {
      const address = { key: "address", name: { en: "Address", ar: "العنوان" }, description: null, kind: "url" as const, required: true, ownHost: true };
      const preview: LibraryPreview = {
        package: summary, declaration: { ...declaration, hosts: [], settings: [address] }, installedVersion: null, more: null, connectors: [], scripts: [], problems: [], items: [],
        runbooks: [{ key: "restart", name: { en: "Restart a service", ar: "إعادة تشغيل خدمة" }, description: null, proposedRisk: "Medium", changesSystems: true,
          stepNames: [{ en: "Launch the job", ar: "تشغيل المهمة" }], steps: ["automation:ansible/launch"], hosts: ["{{settings.address}}"], permissions: [] }],
      };
      withIntl(<PackageRunbooks preview={preview} />, locale);
      expect(screen.getByText(name)).toBeInTheDocument();
      expect(screen.getByText(new RegExp(risk))).toBeInTheDocument();
      expect(screen.getByText(help)).toBeInTheDocument();
      expect(screen.getByText(own)).toBeInTheDocument();
      expect(screen.getByText("automation:ansible/launch")).toBeInTheDocument();
    });

  it("sends settings and only the secrets entered, and shows field problems", async () => {
    const install: LibraryInstall = {
      key: "jira", package: { ...summary, status: "Installed" }, status: "NeedsConfiguration", declaration, settings: {}, secretsSet: [], configuredAt: null,
      items: [], versions: [], etag: "\"1\"",
    };
    const fetchMock = vi.fn().mockResolvedValue(new Response(JSON.stringify({ code: "validation-failed", errors: { "settings.siteUrl": ["Use a declared host."] } }), { status: 400 }));
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<LibraryConfiguration install={install} csrfToken="csrf" />, "ar");
    fireEvent.change(screen.getByLabelText(/عنوان موقع جيرا/), { target: { value: "https://jira.example.com" } });
    fireEvent.click(screen.getByRole("button", { name: "حفظ وتفعيل" }));
    expect(await screen.findByTestId("problems-summary")).toHaveTextContent("Use a declared host.");
    expect(screen.getAllByText("Use a declared host.")).toHaveLength(2);
    expect(JSON.parse(fetchMock.mock.calls[0]![1].body as string)).toEqual({ settings: { siteUrl: "https://jira.example.com" }, secrets: {} });
  });

  it("makes a data list a lookup of a connector's operation", async () => {
    const fetchMock = vi.fn().mockResolvedValue(ok({}));
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<DataListLookup list={{ id: "l1", key: "projects", name: { en: "Projects", ar: null }, description: { en: null, ar: null }, columns: [], items: [], app: null, etag: "\"1\"", updatedAt: now }}
      connectors={[{ id: "c1", name: "Jira", active: true, operations: [{ key: "list-projects", name: { en: "List projects", ar: null } }] }]} csrfToken="csrf" />);
    fireEvent.change(screen.getByLabelText("REST connector"), { target: { value: "c1" } });
    fireEvent.change(screen.getByLabelText("GET operation"), { target: { value: "list-projects" } });
    fireEvent.change(screen.getByLabelText("Path of the list"), { target: { value: "values" } });
    fireEvent.click(screen.getByRole("button", { name: "Save and read now" }));
    await waitFor(() => expect(fetchMock).toHaveBeenCalled());
    expect(JSON.parse(fetchMock.mock.calls[0]![1].body as string)).toMatchObject({ connectorId: "c1", operation: "list-projects", itemsPath: "values", valuePath: "id", cacheMinutes: 15 });
    expect(textOf({ en: null, ar: "عربي" }, "en")).toBe("عربي");
  });
});
