import { Suspense } from "react";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { SystemStatus } from "@/components/SystemStatus";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/system-status">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "status" });
  return { title: t("heading") };
}

/**
 * Live status of the installation's services and its license mode (task D2), for administrators.
 * Task N3 (decision 6 of the Phase 3 plan): moved from /status, which is now the public status page.
 */
export default async function SystemStatusPage({ params }: PageProps<"/[locale]/system-status">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { user } = await requireSignedIn(locale, `/${locale}/system-status`);
  const t = await getTranslations({ locale, namespace: "status" });
  // Administrators, also while their second factor is still to be asked (the same health is open at the API's /health).
  const allowed = [...(user?.permissions ?? []), ...(user?.pendingPermissions ?? [])].some((p) => p === "settings.manage" || p === "installation.manage");
  return (
    <div className="space-y-6">
      <h1 className="text-3xl font-bold text-brand">{t("heading")}</h1>
      {!allowed ? <p role="alert">{t("noAccess")}</p> : (
        <Suspense fallback={<p role="status">{t("checking")}</p>}>
          <SystemStatus />
        </Suspense>
      )}
    </div>
  );
}
