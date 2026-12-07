import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { SurveyEditor } from "@/components/surveys/Surveys";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import type { GroupSummary, Role } from "@/lib/directory";
import { getDisplayFormat } from "@/lib/display";
import { formatNumber } from "@/lib/format";
import type { FormDetail, FormSummary } from "@/lib/forms/types";
import { textIn } from "@/lib/improvement";
import type { Locale } from "@/lib/incidents";
import type { Survey, SurveyResults } from "@/lib/surveys";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/surveys/[id]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "settings.sections.surveys" });
  return { title: t("title") };
}

/** One survey (task P3): its settings, starting and stopping it, and its results of the last 6 months. */
export default async function SurveyPage({ params }: PageProps<"/[locale]/settings/surveys/[id]">) {
  const { locale, id } = await params;
  if (!/^[0-9a-f-]{36}$/i.test(id)) notFound();
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/surveys/${id}`);
  const t = await getTranslations({ locale, namespace: "surveys.results" });
  const tList = await getTranslations({ locale, namespace: "surveys.list" });
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("surveys.manage")) {
    return <p role="alert">{tList("noAccess")}</p>;
  }
  const token = session.data.accessToken;
  const [survey, results, forms, groups, roles, format] = await Promise.all([
    getJsonAs<Survey>(`/api/v1/surveys/${id}`, token, tenant),
    getJsonAs<SurveyResults>(`/api/v1/surveys/${id}/results`, token, tenant),
    getJsonAs<FormSummary[]>("/api/v1/forms", token, tenant),
    getJsonAs<GroupSummary[]>("/api/v1/groups", token, tenant),
    getJsonAs<Role[]>("/api/v1/roles", token, tenant),
    getDisplayFormat(),
  ]);
  if (!survey) notFound();
  const surveyForms = (forms ?? []).filter((f) => f.kind === "Survey" && f.state === "Published");
  const details = await Promise.all(surveyForms.map((f) => getJsonAs<FormDetail>(`/api/v1/forms/${f.id}`, token, tenant)));
  const lang = locale as Locale;
  const n = (v: number | null, decimals = 0) => (v === null ? t("noData") : formatNumber(Number(v.toFixed(decimals)), locale, format.digits));
  const cell = "border-b border-line px-2 py-1 text-start";
  return (
    <section aria-labelledby="survey-heading" className="space-y-8">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <h2 id="survey-heading" className="text-2xl font-bold" dir="auto">{textIn(survey.name, lang)}</h2>
        <Link href="/settings/surveys" className="font-semibold text-brand underline-offset-4 hover:underline">{t("back")}</Link>
      </div>
      <p>{survey.active ? tList("active") : tList("inactive")} · {tList("counts", { sent: survey.sent, answers: survey.answers })}</p>
      <SurveyEditor survey={survey} csrfToken={session.data.csrfToken}
        forms={surveyForms.map((f, i) => ({ id: f.id, key: f.key, name: f.name, fields: (details[i]?.draftFields ?? []).map((d) => ({ key: d.field.key, type: d.field.type })) }))}
        groups={(groups ?? []).filter((g) => g.active).map((g) => ({ id: g.id, name: g.name }))}
        roles={(roles ?? []).map((r) => ({ key: r.key, name: r.name }))} />
      <section aria-labelledby="results-heading" className="space-y-4" data-testid="survey-results">
        <h2 id="results-heading" className="text-xl font-bold">{t("heading")}</h2>
        {!results ? <p role="alert">{t("unavailable")}</p> : (
          <>
            <dl className="grid gap-3 sm:grid-cols-4">
              <div className="rounded-control border border-line p-3"><dt className="text-sm">{t("responses")}</dt><dd className="text-2xl font-bold">{n(results.responses)}</dd></div>
              <div className="rounded-control border border-line p-3"><dt className="text-sm">{t("averageScore")}</dt><dd className="text-2xl font-bold">{n(results.averageScore, 1)}</dd></div>
              <div className="rounded-control border border-line p-3"><dt className="text-sm">{t("netScore")}</dt><dd className="text-2xl font-bold">{n(results.netScore, 1)}</dd></div>
              <div className="rounded-control border border-line p-3"><dt className="text-sm">{t("averageEffort")}</dt><dd className="text-2xl font-bold">{n(results.averageEffort, 1)}</dd></div>
            </dl>
            <p className="text-sm text-ink-muted">{t("netExplained")}</p>
            {results.questions.map((q) => (
              <div key={q.key} className="space-y-1">
                <h3 className="font-semibold" dir="auto">{textIn(q.label, lang)}</h3>
                <p className="text-sm">{t("answered", { count: q.answered })}{q.average !== null && <> · {t("average", { value: n(q.average, 1) })}</>}</p>
                {q.counts.length > 0 && (
                  <div className="overflow-x-auto rounded-card border border-line bg-surface shadow-card" tabIndex={0} role="region" aria-label={textIn(q.label, lang) || q.key}>
                    <table className="min-w-[16rem] border-collapse text-sm">
                      <caption className="sr-only">{textIn(q.label, lang)}</caption>
                      <thead><tr><th scope="col" className={cell}>{t("answer")}</th><th scope="col" className={`${cell} text-end`}>{t("count")}</th></tr></thead>
                      <tbody>{q.counts.map((c) => (
                        <tr key={c.value}><td className={cell}>{c.label ? textIn(c.label, lang) : c.value === "true" ? t("yes") : c.value === "false" ? t("no") : n(Number(c.value))}</td><td className={`${cell} text-end tabular-nums`}>{n(c.count)}</td></tr>
                      ))}</tbody>
                    </table>
                  </div>
                )}
                {q.texts.length > 0 && (
                  <ul className="list-disc space-y-1 ps-5 text-sm">{q.texts.map((text, i) => <li key={i} dir="auto">{text}</li>)}</ul>
                )}
              </div>
            ))}
            {results.byService.length > 0 && (
              <div className="overflow-x-auto rounded-card border border-line bg-surface shadow-card" tabIndex={0} role="region" aria-label={t("byService")}>
                <table className="min-w-[20rem] border-collapse text-sm">
                  <caption className="px-3 py-2 text-start font-semibold">{t("byService")}</caption>
                  <thead><tr><th scope="col" className={cell}>{t("service")}</th><th scope="col" className={`${cell} text-end`}>{t("responses")}</th><th scope="col" className={`${cell} text-end`}>{t("averageScore")}</th></tr></thead>
                  <tbody>{results.byService.map((r) => (
                    <tr key={r.key}><td className={cell}>{r.name ? textIn(r.name, lang) : t("none")}</td><td className={`${cell} text-end`}>{n(r.responses)}</td><td className={`${cell} text-end`}>{n(r.averageScore, 1)}</td></tr>
                  ))}</tbody>
                </table>
              </div>
            )}
          </>
        )}
      </section>
    </section>
  );
}
