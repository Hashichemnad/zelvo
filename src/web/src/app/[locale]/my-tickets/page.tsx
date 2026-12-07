import { getTranslations, setRequestLocale } from "next-intl/server";
import { Pagination } from "@/components/incidents/IncidentTable";
import { TicketProgressList } from "@/components/portal/TicketProgress";
import { ServiceOffers } from "@/components/catalog/ServiceOffers";
import type { ServiceOffer } from "@/lib/catalog";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { PersonAssets } from "@/components/assets/PersonAssets";
import type { PersonAsset } from "@/lib/assets";
import { getDisplayFormat } from "@/lib/display";
import { portalTicketTypes, type PortalTicketPage } from "@/lib/portal";
import { requireSignedIn } from "@/lib/signed-in";
import { PortalPage } from "@/components/portal/PortalLayout";
import { buttonClass, EmptyState, PageHeader } from "@/components/ui";

export async function generateMetadata({ params }: PageProps<"/[locale]/my-tickets">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "portal.tickets" });
  return { title: t("title") };
}

/**
 * "My tickets" (module 4, task D2): every ticket the person asked for, of every record type, with
 * where it is and which team has it. My approvals come with task C3 (decided 2026-11-24).
 */
export default async function MyTicketsPage({ params, searchParams }: PageProps<"/[locale]/my-tickets">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant } = await requireSignedIn(locale, `/${locale}/my-tickets`);
  const t = await getTranslations({ locale, namespace: "portal.tickets" });
  const tAssets = await getTranslations({ locale, namespace: "assets.mine" });
  const search = await searchParams;
  const type = typeof search.type === "string" && (portalTicketTypes as string[]).includes(search.type) ? search.type : "";
  const open = search.open === "false" ? "false" : "true";
  const requested = Number(search.page);
  const page = Number.isInteger(requested) && requested > 0 && requested < 10_000 ? requested : 1;
  const filter: Record<string, string> = { open, ...(type ? { type } : {}) };
  const [tickets, format, offers, assets] = await Promise.all([
    getJsonAs<PortalTicketPage>(`/api/v1/me/tickets?${new URLSearchParams({ ...filter, page: String(page), pageSize: "20" })}`, session.data.accessToken, tenant),
    getDisplayFormat(),
    // Task C5: services Zelvo offers the person.
    getJsonAs<ServiceOffer[]>("/api/v1/me/offers", session.data.accessToken, tenant),
    // Task G3: the assets assigned to the person.
    getJsonAs<PersonAsset[]>("/api/v1/me/assets", session.data.accessToken, tenant),
  ]);
  const input = "rounded-control border border-line bg-surface px-3 py-2";
  return (
    <PortalPage testId="my-tickets-page">
      <PageHeader title={t("title")} description={t("intro")} actions={<Link href="/" className={buttonClass("primary")}>{t("new")}</Link>} />
      <ServiceOffers offers={offers ?? []} display={{ locale, ...format }} csrfToken={session.data.csrfToken} />
      <form method="get" className="flex flex-wrap items-end gap-3 rounded-card border border-line bg-surface p-(--space-card) shadow-card" aria-label={t("filters")}>
        <div className="space-y-1">
          <label htmlFor="tickets-open" className="block text-sm">{t("show")}</label>
          <select id="tickets-open" name="open" defaultValue={open} className={input}>
            <option value="true">{t("openOnly")}</option>
            <option value="false">{t("all")}</option>
          </select>
        </div>
        <div className="space-y-1">
          <label htmlFor="tickets-type" className="block text-sm">{t("type")}</label>
          <select id="tickets-type" name="type" defaultValue={type} className={input}>
            <option value="">{t("anyType")}</option>
            {portalTicketTypes.map((v) => <option key={v} value={v}>{t(`types.${v}`)}</option>)}
          </select>
        </div>
        <button type="submit" className={buttonClass("secondary")}>{t("apply")}</button>
      </form>
      {!tickets ? <p role="alert">{t("unavailable")}</p> : tickets.items.length === 0 ? <EmptyState title={t(open === "true" ? "emptyOpen" : "empty")} action={<Link href="/" className={buttonClass("secondary")}>{t("new")}</Link>} /> : (
        <>
          <TicketProgressList tickets={tickets.items} display={{ locale, ...format }} />
          <Pagination page={tickets.page} pageSize={tickets.pageSize} totalCount={tickets.totalCount} query={filter} basePath="/my-tickets" />
        </>
      )}
      {assets && assets.length > 0 && (
        <section aria-labelledby="my-assets-heading" className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card">
          <h2 id="my-assets-heading" className="text-xl font-bold">{tAssets("title")}</h2>
          <PersonAssets assets={assets} display={{ locale, ...format }} staff={false} />
          <Link href="/my-assets" className="text-sm font-semibold text-brand underline-offset-4 hover:underline">{tAssets("open")}</Link>
        </section>
      )}
      <p className="text-sm text-ink-muted">{t("approvalsLater")}</p>
    </PortalPage>
  );
}
