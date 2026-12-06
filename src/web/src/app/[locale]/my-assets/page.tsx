import { getTranslations, setRequestLocale } from "next-intl/server";
import { PersonAssets } from "@/components/assets/PersonAssets";
import { getJsonAs } from "@/lib/api";
import type { PersonAsset } from "@/lib/assets";
import { getDisplayFormat } from "@/lib/display";
import { requireSignedIn } from "@/lib/signed-in";
import { PortalPage } from "@/components/portal/PortalLayout";
import { Card, PageHeader } from "@/components/ui";

export async function generateMetadata({ params }: PageProps<"/[locale]/my-assets">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "assets.mine" });
  return { title: t("title") };
}

/** My assets (task G3): the laptops, phones and other assets assigned to the person, with their warranty. */
export default async function MyAssetsPage({ params }: PageProps<"/[locale]/my-assets">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant } = await requireSignedIn(locale, `/${locale}/my-assets`);
  const t = await getTranslations({ locale, namespace: "assets.mine" });
  const [assets, format] = await Promise.all([getJsonAs<PersonAsset[]>("/api/v1/me/assets", session.data.accessToken, tenant), getDisplayFormat()]);
  return (
    <PortalPage>
      <PageHeader title={t("title")} description={t("intro")} />
      {!assets ? <p role="alert">{t("unavailable")}</p> : <Card><PersonAssets assets={assets} display={{ locale, ...format }} staff={false} /></Card>}
    </PortalPage>
  );
}
