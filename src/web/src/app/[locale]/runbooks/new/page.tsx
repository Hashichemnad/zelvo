import { getTranslations, setRequestLocale } from "next-intl/server";
import { NewRunbook } from "@/components/runbooks/NewRunbook";
import { Card, PageHeader } from "@/components/ui";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/runbooks/new">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "runbooks" });
  return { title: t("new") };
}

/** A new runbook (module 29, task R1; runbooks.manage): its key and names; the steps are written on its page. */
export default async function NewRunbookPage({ params }: PageProps<"/[locale]/runbooks/new">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, user } = await requireSignedIn(locale, `/${locale}/runbooks/new`);
  const t = await getTranslations({ locale, namespace: "runbooks" });
  return (
    <section className="space-y-(--space-gap)">
      <PageHeader title={t("new")} description={t("newIntro")} back={{ href: "/runbooks", label: t("back") }} />
      {user?.permissions.includes("runbooks.manage") ? <Card><NewRunbook csrfToken={session.data.csrfToken} /></Card> : <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>}
    </section>
  );
}
