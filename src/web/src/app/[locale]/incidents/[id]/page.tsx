import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { conversationEvents, loadIncidentRecord } from "@/components/incidents/IncidentRecord";
import { RecordHeader, RecordLayout, RecordTabs } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { isId } from "@/lib/incident-pages";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/incidents/[id]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "incidents" });
  return { title: t("title") };
}

/**
 * One incident for staff on the record page pattern (task U2): the summary header with chips and
 * actions, the work panel, the tabs (details, conversation, related, history) and the side panel
 * with the customer, configuration items and the AI assistant.
 */
export default async function IncidentPage({ params }: PageProps<"/[locale]/incidents/[id]">) {
  const { locale, id } = await params;
  setRequestLocale(locale);
  if (!isId(id)) notFound();
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/incidents/${id}`);
  const t = await getTranslations({ locale, namespace: "incidents" });
  const tUi = await getTranslations({ locale, namespace: "ui.record" });
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("incidents.read")) {
    return <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>;
  }
  const record = await loadIncidentRecord({
    id, locale, token: session.data.accessToken, tenant, csrfToken: session.data.csrfToken, permissions, view: "page",
  });
  if (!record) {
    return (
      <section className="space-y-4">
        <p role="alert">{t("notFound")}</p>
        <Link href="/incidents" className="font-semibold text-brand underline">{t("backToList")}</Link>
      </section>
    );
  }
  const { incident } = record;

  return (
    <article aria-labelledby="incident-heading" className="space-y-(--space-gap)" data-layout="wide">
      <RecordHeader client={{ kind: "ticket", id }} headingId="incident-heading" backHref="/incidents" backLabel={t("backToList")} number={incident.number} title={incident.title}
        chips={record.chips} actions={record.actions} />
      <RecordLayout labelledBy="incident-heading" sideLabel={tUi("side")}
        main={<>{record.work}<RecordTabs label={tUi("tabs")} tabs={record.tabs} revealOn={conversationEvents} /></>}
        side={record.side} />
    </article>
  );
}
