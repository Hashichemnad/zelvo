import { connection } from "next/server";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { AdminHome } from "@/components/home/AdminHome";
import { getDisplayFormat } from "@/lib/display";
import { homesFor } from "@/lib/home";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "admin" });
  return { title: t("title") };
}

/** The admin home at its own address (task U4); `/` shows it too as administrators' first home (UI-4, decision 7). */
export default async function AdminHomePage({ params }: PageProps<"/[locale]/admin">) {
  const { locale } = await params;
  setRequestLocale(locale);
  await connection();
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/admin`);
  const display = await getDisplayFormat();
  return <AdminHome user={user} token={session.data.accessToken} tenant={tenant} locale={locale} display={display} homes={homesFor(user)} />;
}
