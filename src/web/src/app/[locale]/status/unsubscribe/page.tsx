import { getTranslations, setRequestLocale } from "next-intl/server";
import { StatusSubscriptionAction } from "@/components/status-page/StatusSubscriptions";
import { Link } from "@/i18n/navigation";
import { PageHeader } from "@/components/ui";

export async function generateMetadata({ params }: PageProps<"/[locale]/status/unsubscribe">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "statusPage.subscribe" });
  return { title: t("unsubscribeTitle"), referrer: "no-referrer" };
}

/** Task N4: the link of a status page message (unsubscribe): one click, no sign-in. */
export default async function StatusUnsubscribePage({ params, searchParams }: PageProps<"/[locale]/status/unsubscribe">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const t = await getTranslations({ locale, namespace: "statusPage.subscribe" });
  const token = (await searchParams).token;
  return (
    <section aria-labelledby="status-unsubscribe-heading" className="space-y-4">
      <PageHeader titleId="status-unsubscribe-heading" title={t("unsubscribeTitle")} />
      <p>{t("unsubscribeIntro")}</p>
      <StatusSubscriptionAction action="unsubscribe" token={typeof token === "string" ? token : ""} />
      <p><Link href="/status" className="font-semibold text-brand underline">{t("back")}</Link></p>
    </section>
  );
}
