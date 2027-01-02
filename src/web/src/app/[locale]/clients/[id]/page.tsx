import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { ClientAccessForm, ClientDetailsForm } from "@/components/clients/ClientForms";
import { ClientContractCard } from "@/components/clients/ClientContractCard";
import { ClientAdministratorForm, ClientLeavingCard, ClientPortalCard } from "@/components/clients/ClientPortal";
import { Localized } from "@/components/directory/common";
import { Badge, Card, Fact, PageHeader, buttonClass } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import type { CustomDomain } from "@/lib/branding";
import type { ClientDetail, ClientTemplate } from "@/lib/clients";
import type { GroupSummary } from "@/lib/directory";
import { getDisplayFormat } from "@/lib/display";
import { formatDateTime, formatNumber } from "@/lib/format";
import { requireSignedIn } from "@/lib/signed-in";
import { contractMonths, todayIn, type ClientContract } from "@/lib/time";

export async function generateMetadata({ params }: PageProps<"/[locale]/clients/[id]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "clients.detail" });
  return { title: t("title") };
}

/** One client (task T1): its people and open tickets, its details, and who serves it. */
export default async function ClientPage({ params }: PageProps<"/[locale]/clients/[id]">) {
  const { locale, id } = await params;
  setRequestLocale(locale);
  if (!/^[0-9a-f-]{36}$/i.test(id)) notFound();
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/clients/${id}`);
  const [t, tList, format, detail] = await Promise.all([
    getTranslations({ locale, namespace: "clients.detail" }), getTranslations({ locale, namespace: "clients.list" }), getDisplayFormat(),
    getJsonAs<ClientDetail>(`/api/v1/clients/${id}`, session.data.accessToken, tenant),
  ]);
  if (!detail) notFound();
  const l = locale as "en" | "ar";
  const manage = user?.permissions.includes("clients.manage") ?? false;
  const token = session.data.accessToken;
  const may = (permission: string) => manage && (user?.permissions.includes(permission) ?? false);
  const billing = user?.permissions.includes("billing.read") ?? false;
  const [groups, domains, templates, contracts] = await Promise.all([
    manage ? getJsonAs<GroupSummary[]>("/api/v1/groups", token, tenant) : null,
    may("branding.manage") ? getJsonAs<CustomDomain[]>("/api/v1/settings/branding/domains", token, tenant) : null,
    may("setup.manage") ? getJsonAs<ClientTemplate[]>("/api/v1/setup/templates", token, tenant) : null,
    // Task T3: the hours a month its contract covers.
    manage || billing ? getJsonAs<ClientContract[]>(`/api/v1/clients/${id}/contracts`, token, tenant) : null,
  ]);
  const { client } = detail;
  const n = (value: number) => formatNumber(value, locale, format.digits);
  return (
    <section aria-labelledby="client-heading" className="space-y-(--space-gap)" data-testid="client-page">
      <PageHeader title={<Localized text={client.name} locale={l} />} titleId="client-heading" eyebrow={client.key} back={{ href: "/clients", label: tList("title") }}
        meta={<Badge tone={client.active ? "ok" : "neutral"} dot>{tList(client.active ? "active" : "inactive")}</Badge>}
        actions={
          <>
            {billing && <Link href={`/reports/billing?client=${client.id}`} className={buttonClass("secondary")} data-testid="client-report">{t("report")}</Link>}
            <Link href={`/incidents?client=${client.id}`} className={buttonClass("secondary")}>{t("incidents")}</Link>
          </>
        } />
      <Card>
        <dl className="grid gap-4 sm:grid-cols-3">
          <Fact label={t("people")}>{n(detail.people)}</Fact>
          <Fact label={t("openTickets")}>{n(detail.openTickets)}</Fact>
          <Fact label={t("since")}>{formatDateTime(new Date(client.createdAt), { locale, ...format })}</Fact>
        </dl>
      </Card>
      {contracts && (
        <ClientContractCard clientId={client.id} contracts={contracts} canChange={manage} months={contractMonths(todayIn(format.timeZone))} display={{ locale, digits: format.digits }} csrfToken={session.data.csrfToken} />
      )}
      {manage && groups ? (
        <div className="grid items-start gap-(--space-gap) xl:grid-cols-2">
          <ClientDetailsForm client={client} csrfToken={session.data.csrfToken} />
          <ClientAccessForm detail={detail} groups={groups} csrfToken={session.data.csrfToken} />
          <ClientPortalCard client={client} domains={domains?.filter((d) => d.clientId === client.id) ?? null} templates={templates} permissions={user?.permissions ?? []} csrfToken={session.data.csrfToken} />
          <ClientAdministratorForm client={client} csrfToken={session.data.csrfToken} />
          <ClientLeavingCard client={client} csrfToken={session.data.csrfToken} />
        </div>
      ) : (
        <Card>
          <dl className="grid gap-4 sm:grid-cols-2">
            <Fact label={t("groups")}>{detail.groups.length > 0 ? detail.groups.map((g, i) => <span key={g.id}>{i > 0 && (locale === "ar" ? "، " : ", ")}<Localized text={g.name} locale={l} /></span>) : "—"}</Fact>
            <Fact label={t("staff")}>{detail.users.length > 0 ? detail.users.map((u) => u.displayName ?? "—").join(locale === "ar" ? "، " : ", ") : "—"}</Fact>
          </dl>
        </Card>
      )}
    </section>
  );
}
