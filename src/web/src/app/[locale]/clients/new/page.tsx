import { getTranslations, setRequestLocale } from "next-intl/server";
import { NewClientForm } from "@/components/clients/ClientForms";
import { PageHeader } from "@/components/ui";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/clients/new">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "clients.form" });
  return { title: t("newTitle") };
}

/** A new client of the managed service provider (task T1, clients.manage). */
export default async function NewClientPage({ params }: PageProps<"/[locale]/clients/new">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, user } = await requireSignedIn(locale, `/${locale}/clients/new`);
  const [t, tList] = await Promise.all([getTranslations({ locale, namespace: "clients.form" }), getTranslations({ locale, namespace: "clients.list" })]);
  return (
    <section aria-labelledby="new-client-heading" className="space-y-(--space-gap)">
      <PageHeader title={t("newTitle")} titleId="new-client-heading" description={t("newIntro")} back={{ href: "/clients", label: tList("title") }} />
      {user?.permissions.includes("clients.manage") ? <NewClientForm csrfToken={session.data.csrfToken} /> : <p role="alert">{tList(user ? "noAccess" : "unavailable")}</p>}
    </section>
  );
}
