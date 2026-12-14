import { getTranslations, setRequestLocale } from "next-intl/server";
import { CobrowseViewer } from "@/components/cobrowse/CobrowseViewer";
import { PageHeader } from "@/components/ui";
import { getJsonAs } from "@/lib/api";
import type { CobrowseSession } from "@/lib/cobrowse";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/cobrowse/[id]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "cobrowse.viewer" });
  return { title: t("title") };
}

/** One co-browse session (module 31, task S2): the requester's portal tab, live, for the agent who asked. */
export default async function CobrowseSessionPage({ params }: PageProps<"/[locale]/cobrowse/[id]">) {
  const { locale, id } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/cobrowse/${id}`);
  const t = await getTranslations({ locale, namespace: "cobrowse.viewer" });
  const tList = await getTranslations({ locale, namespace: "cobrowse.list" });
  if (!user?.permissions.includes("cobrowse.use")) {
    return <p role="alert">{tList(user ? "noAccess" : "unavailable")}</p>;
  }
  const found = await getJsonAs<CobrowseSession>(`/api/v1/cobrowse/sessions/${id}`, session.data.accessToken, tenant);
  if (!found) {
    return <p role="alert">{t("notFound")}</p>;
  }
  return (
    <div data-layout="wide" className="mx-auto max-w-7xl space-y-4">
      <PageHeader
        title={t("heading", { name: found.requesterName })}
        eyebrow={found.ticketNumber ?? undefined}
        description={t("description")}
        back={{ href: "/cobrowse", label: tList("title") }}
      />
      <CobrowseViewer initial={found} csrfToken={session.data.csrfToken} />
    </div>
  );
}
