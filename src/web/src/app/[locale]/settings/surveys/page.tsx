import { getTranslations, setRequestLocale } from "next-intl/server";
import { SurveyEditor, SurveySettingsForm } from "@/components/surveys/Surveys";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import type { GroupSummary, Role } from "@/lib/directory";
import type { FormDetail, FormSummary } from "@/lib/forms/types";
import { textIn } from "@/lib/improvement";
import type { Locale } from "@/lib/incidents";
import type { Survey } from "@/lib/surveys";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/surveys">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "settings.sections.surveys" });
  return { title: t("title") };
}

/** Settings → Surveys (task P3, surveys.manage): the surveys, a new survey on a survey form, and how often a person is asked. */
export default async function SurveySettingsPage({ params }: PageProps<"/[locale]/settings/surveys">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/surveys`);
  const [t, tSection] = await Promise.all([
    getTranslations({ locale, namespace: "surveys.list" }),
    getTranslations({ locale, namespace: "settings.sections.surveys" }),
  ]);
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("surveys.manage")) {
    return <section className="space-y-4"><h2 className="text-2xl font-bold">{tSection("title")}</h2><p role="alert">{t("noAccess")}</p></section>;
  }
  const token = session.data.accessToken;
  const [surveys, settings, forms, groups, roles] = await Promise.all([
    getJsonAs<Survey[]>("/api/v1/surveys", token, tenant),
    getJsonAs<{ frequencyDays: number }>("/api/v1/settings/surveys", token, tenant),
    getJsonAs<FormSummary[]>("/api/v1/forms", token, tenant),
    getJsonAs<GroupSummary[]>("/api/v1/groups", token, tenant),
    getJsonAs<Role[]>("/api/v1/roles", token, tenant),
  ]);
  const surveyForms = (forms ?? []).filter((f) => f.kind === "Survey" && f.state === "Published");
  const details = await Promise.all(surveyForms.map((f) => getJsonAs<FormDetail>(`/api/v1/forms/${f.id}`, token, tenant)));
  const lang = locale as Locale;
  return (
    <section aria-labelledby="surveys-heading" className="space-y-8">
      <h2 id="surveys-heading" className="text-2xl font-bold">{tSection("title")}</h2>
      <p className="max-w-3xl">{t("intro")}</p>
      {!surveys ? <p role="alert">{t("unavailable")}</p> : surveys.length === 0 ? <p>{t("empty")}</p> : (
        <ul className="space-y-2" data-testid="survey-list">
          {surveys.map((s) => (
            <li key={s.id} className="rounded-md border border-line p-3">
              <Link href={`/settings/surveys/${s.id}`} className="font-semibold text-brand underline-offset-4 hover:underline" dir="auto">{textIn(s.name, lang)}</Link>
              <p className="text-sm">{t(`triggers.${s.trigger}`)} · {s.active ? t("active") : t("inactive")} · {t("counts", { sent: s.sent, answers: s.answers })}{s.anonymous && <> · {t("anonymous")}</>}</p>
            </li>
          ))}
        </ul>
      )}
      <SurveyEditor survey={null} csrfToken={session.data.csrfToken}
        forms={surveyForms.map((f, i) => ({ id: f.id, key: f.key, name: f.name, fields: (details[i]?.draftFields ?? []).map((d) => ({ key: d.field.key, type: d.field.type })) }))}
        groups={(groups ?? []).filter((g) => g.active).map((g) => ({ id: g.id, name: g.name }))}
        roles={(roles ?? []).map((r) => ({ key: r.key, name: r.name }))} />
      {settings && <SurveySettingsForm frequencyDays={settings.frequencyDays} csrfToken={session.data.csrfToken} />}
    </section>
  );
}
