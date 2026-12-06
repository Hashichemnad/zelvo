import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { SurveyAnswerForm } from "@/components/surveys/Surveys";
import { Link } from "@/i18n/navigation";
import { apiFetch } from "@/lib/api";
import { textIn } from "@/lib/improvement";
import type { Locale } from "@/lib/incidents";
import type { MySurveyForm } from "@/lib/surveys";
import { requireSignedIn } from "@/lib/signed-in";
import { PortalPage } from "@/components/portal/PortalLayout";
import { Card } from "@/components/ui";

export async function generateMetadata({ params }: PageProps<"/[locale]/surveys/[id]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "surveys.answer" });
  return { title: t("title") };
}

/**
 * Answering a survey (task P3; GOV-5): the survey's introduction, the notice of whether answers are
 * anonymous and how they are used with a link to the privacy notice, then the questions.
 */
export default async function AnswerSurveyPage({ params }: PageProps<"/[locale]/surveys/[id]">) {
  const { locale, id } = await params;
  if (!/^[0-9a-f-]{36}$/i.test(id)) notFound();
  setRequestLocale(locale);
  const { session, tenant } = await requireSignedIn(locale, `/${locale}/surveys/${id}`);
  const t = await getTranslations({ locale, namespace: "surveys.answer" });
  const response = await apiFetch(`/api/v1/me/surveys/${id}`, session.data.accessToken, tenant).catch(() => null);
  if (response?.status === 404) notFound();
  if (!response?.ok) {
    return (
      <section className="space-y-4">
        <h1 className="text-3xl font-bold text-brand">{t("title")}</h1>
        <p role="status">{response?.status === 410 ? t("closed") : t("unavailable")}</p>
        <Link href="/my-tickets" className="font-semibold text-brand underline">{t("back")}</Link>
      </section>
    );
  }
  const survey = (await response.json()) as MySurveyForm;
  const lang = locale as Locale;
  return (
    <PortalPage narrow>
      <h1 id="survey-heading" className="text-2xl font-bold text-ink md:text-3xl" dir="auto">{textIn(survey.name, lang)}</h1>
      {survey.ticketNumber && <p>{t("about")} <span className="font-mono" dir="ltr">{survey.ticketNumber}</span> <span dir="auto">{survey.ticketTitle}</span></p>}
      {textIn(survey.intro, lang) && <p className="max-w-3xl" dir="auto">{textIn(survey.intro, lang)}</p>}
      <aside role="note" aria-label={t("privacyHeading")} className="rounded-card border border-line border-s-4 border-s-brand bg-surface p-3 text-sm text-ink" data-testid="survey-privacy">
        <p>{survey.anonymous ? t("anonymousNotice") : t("namedNotice")}</p>
        <p>{t.rich("privacyLink", { link: (chunks) => <Link href="/privacy" className="font-semibold text-brand underline">{chunks}</Link> })}</p>
      </aside>
      <Card><SurveyAnswerForm survey={survey} csrfToken={session.data.csrfToken} /></Card>
    </PortalPage>
  );
}
