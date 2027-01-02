import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { Localized } from "@/components/directory/common";
import { RunView } from "@/components/runbooks/RunView";
import { Card, RecordHeader, buttonClass } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { isId } from "@/lib/incident-pages";
import type { Locale } from "@/lib/incidents";
import { canSeeRunbooks, type Run } from "@/lib/runbooks";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/runbooks/runs/[id]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "runbooks" });
  return { title: t("run") };
}

/** One run of a runbook, step by step and live (module 29, task R1). */
export default async function RunbookRunPage({ params }: PageProps<"/[locale]/runbooks/runs/[id]">) {
  const { locale, id } = await params;
  setRequestLocale(locale);
  if (!isId(id)) notFound();
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/runbooks/runs/${id}`);
  const t = await getTranslations({ locale, namespace: "runbooks" });
  if (!canSeeRunbooks(user?.permissions ?? [])) return <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>;
  const [run, format] = await Promise.all([getJsonAs<Run>(`/api/v1/runbook-runs/${id}`, session.data.accessToken, tenant), getDisplayFormat()]);
  if (!run) notFound();
  return (
    <article aria-labelledby="run-heading" className="space-y-(--space-gap)">
      <RecordHeader headingId="run-heading" backHref="/runbooks/runs" backLabel={t("backToRuns")} number={run.run.number} title={<Localized text={run.run.runbook.name} locale={locale as Locale} />}
        client={run.run.ticket ? { kind: "ticket", id: run.run.ticket.id } : run.run.alertGroup ? { kind: "alert-group", id: run.run.alertGroup.id }
          : run.run.configurationItem ? { kind: "configuration-item", id: run.run.configurationItem.id } : undefined}
        actions={<Link href={`/runbooks/${run.run.runbook.id}`} className={buttonClass("secondary", "sm")}>{t("openRunbook")}</Link>} />
      <Card><RunView initial={run} csrfToken={session.data.csrfToken} display={{ locale, ...format }} /></Card>
    </article>
  );
}
