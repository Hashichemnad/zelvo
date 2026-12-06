import { getTranslations, setRequestLocale } from "next-intl/server";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { formatDateTime } from "@/lib/format";
import { textIn } from "@/lib/improvement";
import type { Locale } from "@/lib/incidents";
import type { MySurvey } from "@/lib/surveys";
import { requireSignedIn } from "@/lib/signed-in";
import { PortalPage } from "@/components/portal/PortalLayout";
import { EmptyState, PageHeader } from "@/components/ui";

export async function generateMetadata({ params }: PageProps<"/[locale]/surveys">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "surveys.mine" });
  return { title: t("title") };
}

/** The surveys the signed-in person was asked to answer (task P3), newest first. */
export default async function MySurveysPage({ params }: PageProps<"/[locale]/surveys">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant } = await requireSignedIn(locale, `/${locale}/surveys`);
  const t = await getTranslations({ locale, namespace: "surveys.mine" });
  const [surveys, format] = await Promise.all([
    getJsonAs<MySurvey[]>("/api/v1/me/surveys", session.data.accessToken, tenant),
    getDisplayFormat(),
  ]);
  const display = { locale, ...format };
  return (
    <PortalPage>
      <PageHeader title={t("title")} description={t("intro")} />
      {!surveys ? <p role="alert">{t("unavailable")}</p> : surveys.length === 0 ? <div role="status"><EmptyState title={t("empty")} /></div> : (
        <ul className="grid gap-3 md:grid-cols-2" data-testid="my-surveys">
          {surveys.map((s) => (
            <li key={s.invitationId} className="space-y-1 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card">
              <Link href={`/surveys/${s.invitationId}`} className="text-lg font-semibold text-brand underline-offset-4 hover:underline" dir="auto">{textIn(s.name, locale as Locale)}</Link>
              <p className="text-sm text-ink-muted">
                {s.ticketNumber && <><span>{t("about")}</span> <span className="font-mono" dir="ltr">{s.ticketNumber}</span> · </>}
                {t("until", { date: formatDateTime(new Date(s.expiresAt), display) })}
                {s.anonymous && <> · {t("anonymous")}</>}
              </p>
            </li>
          ))}
        </ul>
      )}
    </PortalPage>
  );
}
