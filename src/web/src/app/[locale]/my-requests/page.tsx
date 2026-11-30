import { getTranslations, setRequestLocale } from "next-intl/server";
import { RequestTable } from "@/components/catalog/ServiceRequests";
import { Pagination } from "@/components/incidents/IncidentTable";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import type { ServiceRequestPage } from "@/lib/catalog";
import { requireSignedIn } from "@/lib/signed-in";
import { PortalPage } from "@/components/portal/PortalLayout";
import { buttonClass, EmptyState, PageHeader } from "@/components/ui";

export async function generateMetadata({ params }: PageProps<"/[locale]/my-requests">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "catalog.requests" });
  return { title: t("myTitle") };
}

/** "My requests" (task C2; reused by the portal, D2): the service requests made by or for the user. */
export default async function MyRequestsPage({ params, searchParams }: PageProps<"/[locale]/my-requests">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant } = await requireSignedIn(locale, `/${locale}/my-requests`);
  const t = await getTranslations({ locale, namespace: "catalog.requests" });
  const requested = Number((await searchParams).page);
  const page = Number.isInteger(requested) && requested > 0 && requested < 10_000 ? requested : 1;
  const [requests, format] = await Promise.all([
    getJsonAs<ServiceRequestPage>(`/api/v1/service-requests?${new URLSearchParams({ mine: "true", parts: "false", page: String(page), pageSize: "25" })}`, session.data.accessToken, tenant),
    getDisplayFormat(),
  ]);
  return (
    <PortalPage>
      <PageHeader title={t("myTitle")} description={t("myIntro")} actions={<Link href="/catalog" className={buttonClass("primary")}>{t("newRequest")}</Link>} />
      {!requests ? <p role="alert">{t("unavailable")}</p> : requests.items.length === 0 ? <EmptyState title={t("myEmpty")} /> : (
        <>
          <div className="overflow-hidden rounded-card border border-line bg-surface text-ink shadow-card"><RequestTable requests={requests.items} basePath="/my-requests" staff={false} display={{ locale, ...format }} /></div>
          <Pagination page={requests.page} pageSize={requests.pageSize} totalCount={requests.totalCount} query={{}} basePath="/my-requests" />
        </>
      )}
    </PortalPage>
  );
}
