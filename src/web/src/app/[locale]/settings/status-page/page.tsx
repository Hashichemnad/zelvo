import { getTranslations, setRequestLocale } from "next-intl/server";
import { StatusPageSettingsForm } from "@/components/status-page/StatusPageSettingsForm";
import { getJsonAs } from "@/lib/api";
import type { CiPage } from "@/lib/cmdb";
import type { StatusComponent, StatusPageSettings } from "@/lib/status-page";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/status-page">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "settings.sections.statusPage" });
  return { title: t("title") };
}

/** Settings → Status page (module 26, task N3; statuspage.manage): on or off, automatic publishing, the page's host and its components. */
export default async function StatusPageSettingsPage({ params }: PageProps<"/[locale]/settings/status-page">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/status-page`);
  const [t, tSection] = await Promise.all([
    getTranslations({ locale, namespace: "statusPage.settings" }),
    getTranslations({ locale, namespace: "settings.sections.statusPage" }),
  ]);
  const permissions = user?.permissions ?? [];
  const token = session.data.accessToken;
  const allowed = permissions.includes("statuspage.manage");
  const [settings, components, services, applications] = allowed
    ? await Promise.all([
      getJsonAs<StatusPageSettings>("/api/v1/settings/status-page", token, tenant),
      getJsonAs<StatusComponent[]>("/api/v1/status-page/components", token, tenant),
      permissions.includes("cmdb.read") ? getJsonAs<CiPage>("/api/v1/cmdb/items?family=BusinessService&pageSize=100", token, tenant) : Promise.resolve(null),
      permissions.includes("cmdb.read") ? getJsonAs<CiPage>("/api/v1/cmdb/items?family=Application&pageSize=100", token, tenant) : Promise.resolve(null),
    ])
    : [null, null, null, null];
  const items = [...(services?.items ?? []), ...(applications?.items ?? [])].map((i) => ({ id: i.id, number: i.number, name: i.name }));
  return (
    <section aria-labelledby="status-settings-heading" className="space-y-6">
      <h2 id="status-settings-heading" className="text-2xl font-bold">{tSection("title")}</h2>
      {!settings || !components ? <p role="alert">{t("noAccess")}</p> : (
        <>
          <p className="max-w-2xl">{t("intro")}</p>
          <StatusPageSettingsForm settings={settings} components={components} items={items} csrfToken={session.data.csrfToken} />
        </>
      )}
    </section>
  );
}
