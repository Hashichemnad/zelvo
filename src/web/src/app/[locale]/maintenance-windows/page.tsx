import { getTranslations, setRequestLocale } from "next-intl/server";
import { MaintenanceWindows } from "@/components/events/MaintenanceWindows";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import type { CiClass } from "@/lib/cmdb";
import { getDisplayFormat } from "@/lib/display";
import type { MaintenanceWindow } from "@/lib/events";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/maintenance-windows">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "events.maintenance" });
  return { title: t("pageTitle") };
}

/** Maintenance windows (module 22, task N2): those of changes and those added by hand; events.read or changes.read to see, events.manage or changes.manage to add. */
export default async function MaintenanceWindowsPage({ params }: PageProps<"/[locale]/maintenance-windows">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/maintenance-windows`);
  const t = await getTranslations({ locale, namespace: "events.maintenance" });
  const permissions = user?.permissions ?? [];
  if (!permissions.some((p) => p === "events.read" || p === "changes.read")) {
    return (
      <section className="space-y-4">
        <h1 className="text-3xl font-bold text-brand">{t("pageTitle")}</h1>
        <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>
      </section>
    );
  }
  const token = session.data.accessToken;
  const [windows, classes, format] = await Promise.all([
    getJsonAs<MaintenanceWindow[]>("/api/v1/maintenance-windows", token, tenant),
    permissions.includes("cmdb.read") ? getJsonAs<CiClass[]>("/api/v1/cmdb/classes", token, tenant) : Promise.resolve(null),
    getDisplayFormat(),
  ]);
  return (
    <section aria-labelledby="maintenance-heading" className="space-y-6">
      {permissions.includes("events.read") && (
        <Link href="/events" className="text-sm font-semibold text-brand underline-offset-4 hover:underline">{t("back")}</Link>
      )}
      <h1 id="maintenance-heading" className="text-3xl font-bold text-brand">{t("pageTitle")}</h1>
      <p className="max-w-3xl">{t("intro")}</p>
      {!windows ? <p role="alert">{t("unavailable")}</p> : (
        <MaintenanceWindows initial={windows} classes={(classes ?? []).map((c) => ({ id: c.id, path: c.path }))}
          canManage={permissions.some((p) => p === "events.manage" || p === "changes.manage")} csrfToken={session.data.csrfToken} display={{ locale, ...format }} />
      )}
    </section>
  );
}
