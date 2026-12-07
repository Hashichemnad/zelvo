import { Suspense } from "react";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { SystemStatus } from "@/components/SystemStatus";
import { requireSignedIn } from "@/lib/signed-in";
import { PageHeader } from "@/components/ui";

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
  const allowed = (user?.permissions ?? []).some((p) => p === "settings.manage" || p === "installation.manage");
  return (
    <div className="space-y-6">
      <PageHeader title={t("heading")} />
      {!allowed ? <p role="alert">{t("noAccess")}</p> : (
        <Suspense fallback={<p role="status">{t("checking")}</p>}>
          <SystemStatus />
        </Suspense>
      )}
    </div>
  );
}
