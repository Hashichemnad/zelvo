import { getTranslations, setRequestLocale } from "next-intl/server";
import { ClientAccessForm } from "@/components/clients/ClientForms";
import { EmptyState } from "@/components/ui";
import { getJsonAs } from "@/lib/api";
import type { Client, ClientDetail } from "@/lib/clients";
import type { GroupSummary } from "@/lib/directory";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/client-access">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "settings.sections.clientAccess" });
  return { title: t("title") };
}

/** Settings → Client access (task T1): which groups and people serve each client. */
export default async function ClientAccessPage({ params }: PageProps<"/[locale]/settings/client-access">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/client-access`);
  const [t, tSettings] = await Promise.all([getTranslations({ locale, namespace: "clients.access" }), getTranslations({ locale, namespace: "settings" })]);
  const allowed = user?.permissions.includes("clients.manage") ?? false;
  const token = session.data.accessToken;
  const [clients, groups] = allowed
    ? await Promise.all([getJsonAs<Client[]>("/api/v1/clients", token, tenant), getJsonAs<GroupSummary[]>("/api/v1/groups", token, tenant)])
    : [null, null];
  const details = (await Promise.all((clients ?? []).map((c) => getJsonAs<ClientDetail>(`/api/v1/clients/${c.id}`, token, tenant)))).filter((d) => d !== null);
  return (
    <section aria-labelledby="settings-heading" className="space-y-4">
      {!clients || !groups ? <p role="alert">{tSettings(allowed ? "unavailable" : "noAccess")}</p> : (
        <>
          <p className="max-w-3xl">{t("intro")}</p>
          {details.length === 0 ? <EmptyState title={t("noClients")} /> : details.map((d) => (
            <ClientAccessForm key={d.client.id} detail={d} groups={groups} csrfToken={session.data.csrfToken} headingLevel="client" />
          ))}
        </>
      )}
    </section>
  );
}
