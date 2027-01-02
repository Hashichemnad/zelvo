import { getTranslations, setRequestLocale } from "next-intl/server";
import { Localized } from "@/components/directory/common";
import { Badge, DataTable, EmptyState, PageHeader, buttonClass } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import type { Client, ClientMode } from "@/lib/clients";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/clients">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "clients.list" });
  return { title: t("title") };
}

/** Service desk → Clients (task T1): the clients the person serves; administrators see and add every one. */
export default async function ClientsPage({ params }: PageProps<"/[locale]/clients">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/clients`);
  const t = await getTranslations({ locale, namespace: "clients.list" });
  const manage = user?.permissions.includes("clients.manage") ?? false;
  const [clients, mode] = await Promise.all([
    getJsonAs<Client[]>(`/api/v1/clients${manage ? "?includeInactive=true" : ""}`, session.data.accessToken, tenant),
    manage ? getJsonAs<ClientMode>("/api/v1/settings/client-mode", session.data.accessToken, tenant) : null,
  ]);
  return (
    <section aria-labelledby="clients-heading" className="space-y-(--space-gap)">
      <PageHeader title={t("title")} titleId="clients-heading" description={t("intro")}
        actions={manage && (
          <>
            <Link href="/settings/client-access" className={buttonClass("secondary")}>{t("access")}</Link>
            {mode?.enabled && <Link href="/clients/new" className={buttonClass("primary")}>{t("new")}</Link>}
          </>
        )} />
      {!clients ? (
        <p role="alert">{t(user ? "noAccess" : "unavailable")}</p>
      ) : clients.length === 0 ? (
        <EmptyState title={t("empty")} description={mode && !mode.enabled ? t("off") : undefined}
          action={mode && !mode.enabled ? <Link href="/settings/client-mode" className={buttonClass("primary")}>{t("turnOn")}</Link> : undefined} />
      ) : (
        <>
          {mode && <p className="text-sm text-ink-muted" role="status">{t("count", { active: mode.activeClients, max: mode.maxClients })}</p>}
          <DataTable id="clients" caption={t("title")} captionHidden rows={clients} rowKey={(c) => c.id} rowTestId={(c) => `client-row-${c.key}`}
            columns={[
              { key: "name", header: t("name"), cell: (c) => <Link href={`/clients/${c.id}`} className="font-semibold text-brand underline-offset-4 hover:underline"><Localized text={c.name} locale={locale as "en" | "ar"} /></Link> },
              { key: "key", header: t("key"), label: t("key"), cell: (c) => <span className="font-mono" dir="ltr">{c.key}</span> },
              { key: "status", header: t("status"), label: t("status"), cell: (c) => <Badge tone={c.active ? "ok" : "neutral"} dot>{t(c.active ? "active" : "inactive")}</Badge> },
              { key: "domains", header: t("domains"), label: t("domains"), hideOnPhone: true, cell: (c) => c.emailDomains.length > 0 ? <span dir="ltr">{c.emailDomains.join(", ")}</span> : <span className="text-ink-muted">—</span> },
            ]} />
        </>
      )}
    </section>
  );
}
