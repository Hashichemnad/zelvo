import { render, screen } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import type { AnchorHTMLAttributes, ReactNode } from "react";
import en from "../../../messages/en.json";
import ar from "../../../messages/ar.json";
import { ServiceSummaryCard } from "@/components/catalog/ServiceView";
import { ServiceTile } from "@/components/catalog/CatalogBrowser";
import { serviceIcons } from "@/components/catalog/serviceIcons";
import { iconGlyph, type PublishedService, type PublishedServiceSummary } from "@/lib/catalog";
import { LinkTile, PortalHero, PortalSection, RecordHeader, WithSidePanel } from "./PortalLayout";

vi.mock("@/i18n/navigation", () => ({
  usePathname: () => "/",
  useRouter: () => ({ push: vi.fn(), refresh: vi.fn() }),
  Link: ({ href, ...rest }: AnchorHTMLAttributes<HTMLAnchorElement>) => <a href={`/en${href}`} {...rest} />,
}));

function wrap(children: ReactNode, locale: "en" | "ar" = "en") {
  return render(<NextIntlClientProvider locale={locale} messages={locale === "en" ? en : ar}>{children}</NextIntlClientProvider>);
}

describe("portal patterns (UI redesign task U3)", () => {
  it("makes the whole tile one link named by its title and hint, with a decorative icon", () => {
    wrap(<LinkTile href="/catalog" icon={<svg data-testid="icon" />} title="Request a service" hint="Ask for something." testId="portal-request" />);
    const link = screen.getByRole("link", { name: /Request a service/ });
    expect(link).toHaveAttribute("href", "/en/catalog");
    expect(link).toHaveAttribute("data-testid", "portal-request");
    expect(link).toHaveTextContent("Ask for something.");
    expect(screen.getByTestId("icon").parentElement).toHaveAttribute("aria-hidden", "true");
  });

  it("gives the home one h1 and sections their h2 with a 'see all' link", () => {
    wrap(
      <>
        <PortalHero id="h" title="How can we help?"><p>search</p></PortalHero>
        <PortalSection id="s" title="Popular services" action={{ href: "/catalog", label: "All services" }}><p>tiles</p></PortalSection>
      </>,
    );
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
    expect(screen.getByRole("region", { name: "Popular services" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "All services" })).toHaveAttribute("href", "/en/catalog");
  });

  it("heads a requester's ticket with its number, title, chips and a way back", () => {
    wrap(<RecordHeader id="r" backHref="/my-requests" backLabel="Back to my requests" number="REQ-000004" title="New laptop" meta={<span>In progress</span>} actions={<button type="button">PDF</button>} />);
    expect(screen.getByRole("heading", { level: 1, name: "New laptop" })).toHaveAttribute("id", "r");
    expect(screen.getByText("REQ-000004")).toHaveAttribute("dir", "ltr");
    expect(screen.getByRole("link", { name: "Back to my requests" })).toHaveAttribute("href", "/en/my-requests");
    expect(screen.getByText("In progress")).toBeInTheDocument();
  });

  it("puts the side panel in a labelled complementary landmark", () => {
    wrap(<WithSidePanel asideLabel="Service" aside={<p>fee</p>}><p>form</p></WithSidePanel>);
    expect(screen.getByRole("complementary", { name: "Service" })).toHaveTextContent("fee");
  });

  it("draws every catalog icon name with a Lucide icon", () => {
    for (const name of Object.keys(iconGlyph)) expect(serviceIcons[name], name).toBeDefined();
  });
});

const summary: PublishedServiceSummary = {
  id: "0190a8b2-6c1e-7d3a-9f00-1234567890ab", code: "IT-LAPTOP", name: { en: "New laptop", ar: "حاسوب محمول جديد" }, summary: { en: "A laptop for work.", ar: "حاسوب للعمل." },
  icon: "laptop", imageFileId: null, type: "Internal", paid: true, amountAed: 150, days: 3, subServiceCount: 0, state: "Active",
} as PublishedServiceSummary;

describe("catalog cards (UI redesign task U3)", () => {
  it("shows a service as a card whose name is the link, with fee and days as badges", () => {
    wrap(<ul><ServiceTile service={summary} locale="en" digits="latn" /></ul>);
    const card = screen.getByTestId("catalog-service");
    expect(screen.getByRole("link", { name: "New laptop" })).toHaveAttribute("href", `/en/catalog/${summary.id}`);
    expect(card).toHaveTextContent("150");
    expect(card).toHaveTextContent("3");
  });

  it("summarises the service beside its request form in Arabic", () => {
    const service = {
      ...summary, fee: { paid: true, amountAed: 150, notes: { en: null, ar: null } },
      documents: [{ key: "id", name: { en: "Emirates ID", ar: "الهوية الإماراتية" }, description: { en: null, ar: null }, required: true, fileTypes: [], maxSizeMb: null, templateFileId: null }],
    } as unknown as PublishedService;
    wrap(<ServiceSummaryCard service={service} locale="ar" digits="arab" />, "ar");
    const card = screen.getByTestId("service-summary");
    expect(screen.getByRole("heading", { level: 2, name: "حاسوب محمول جديد" })).toBeInTheDocument();
    expect(card).toHaveTextContent("الهوية الإماراتية");
    expect(card).toHaveTextContent("١٥٠");
  });
});
