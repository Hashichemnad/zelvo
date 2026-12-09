"use client";

import { useId, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { BilingualInputs, dangerButton, primaryButton, SaveStatusLine, smallButton, useSaver } from "@/components/directory/common";
import { FormRenderer } from "@/components/forms/FormRenderer";
import { checkAnswers } from "@/lib/forms/check";
import { fieldInput } from "@/components/forms/ui";
import { Link, useRouter } from "@/i18n/navigation";
import { ApiError, deleteRequest, patchJson, postJson, putJson } from "@/lib/client-api";
import type { AnswerError, Answers, FormReferences } from "@/lib/forms/types";
import type { Locale } from "@/lib/incidents";
import { textIn } from "@/lib/improvement";
import {
  experienceMetrics, isAverage, maxTarget, surveyFrequencies, type ExperienceMetric, type ExperienceTarget, type MySurveyForm, type Survey,
  type SurveyFrequency, type SurveyTrigger,
} from "@/lib/surveys";
import { useConfirm } from "@/components/ui/useConfirm";

const bilingual = (v: { en: string; ar: string }) => ({ en: v.en.trim() || null, ar: v.ar.trim() || null });
/** An optional text: left out when empty in both languages (the API refuses an empty bilingual value). */
const optionalBilingual = (v: { en: string; ar: string }) => (v.en.trim() || v.ar.trim() ? bilingual(v) : undefined);
const fromText = (v: { en: string | null; ar: string | null } | null | undefined) => ({ en: v?.en ?? "", ar: v?.ar ?? "" });
const emptyReferences = { users: {}, locations: {}, files: {} } as unknown as FormReferences;

/**
 * Answering a survey (task P3): the survey form's questions, checked in the browser and again by
 * the server's form engine, with the GOV-5 notice of whether answers are anonymous.
 */
export function SurveyAnswerForm({ survey, csrfToken }: { survey: MySurveyForm; csrfToken: string }) {
  const t = useTranslations("surveys.answer");
  const locale = useLocale() as Locale;
  const router = useRouter();
  const id = useId();
  const [answers, setAnswers] = useState<Answers>({});
  const [errors, setErrors] = useState<AnswerError[]>([]);
  const [done, setDone] = useState(false);
  const { status, run, busy } = useSaver();
  if (done) {
    return (
      <div role="status" className="space-y-3 rounded-card border border-ok p-(--space-card) bg-surface shadow-card">
        <p className="font-semibold">{t("thanks")}</p>
        <Link href="/my-tickets" className="font-semibold text-brand underline">{t("back")}</Link>
      </div>
    );
  }

  return (
    <form className="space-y-6" aria-labelledby={`${id}-heading`} noValidate onSubmit={async (e) => {
      e.preventDefault();
      // Checked in the browser first, like the server does; the server checks again.
      const checked = checkAnswers(survey.form.fields.map((f) => f.field), answers, {});
      setErrors(checked.errors);
      if (checked.errors.length > 0) return;
      const sent = await run(async () => {
        try {
          return await postJson(`/v1/me/surveys/${survey.invitationId}`, { formVersionId: survey.form.form?.versionId, answers: checked.toSend }, csrfToken);
        } catch (error) {
          const answerErrors = error instanceof ApiError ? (error.details.formErrors as AnswerError[] | undefined) : undefined;
          if (answerErrors?.length) setErrors(answerErrors);
          throw error;
        }
      });
      if (sent) {
        setDone(true);
        router.refresh();
      }
    }}>
      <h2 id={`${id}-heading`} className="sr-only">{textIn(survey.name, locale)}</h2>
      <FormRenderer fields={survey.form.fields} answers={answers} onChange={setAnswers} defaults={{}} references={emptyReferences}
        errors={errors} contentLocale={locale} locations={[]} csrfToken={csrfToken} idPrefix={`${id}-survey`} />
      <button type="submit" className={primaryButton} disabled={busy}>{t("send")}</button>
      <SaveStatusLine status={status} />
    </form>
  );
}

type Choice = { id: string; name: { en: string | null; ar: string | null } };

/** A new survey or changes to one (task P3, surveys.manage). */
export function SurveyEditor({ survey, forms, groups, roles, csrfToken }: {
  survey: Survey | null;
  forms: (Choice & { key: string; fields: { key: string; type: string }[] })[];
  groups: Choice[];
  roles: { key: string; name: { en: string | null; ar: string | null } }[];
  csrfToken: string;
}) {
  const t = useTranslations("surveys.editor");
  const tTypes = useTranslations("reports.types");
  const locale = useLocale() as Locale;
  const router = useRouter();
  const id = useId();
  const { status, run, busy } = useSaver();
  const [name, setName] = useState(fromText(survey?.name));
  const [intro, setIntro] = useState(fromText(survey?.intro));
  const [formId, setFormId] = useState(survey?.formId ?? forms[0]?.id ?? "");
  const [trigger, setTrigger] = useState<SurveyTrigger>(survey?.trigger ?? "AfterResolution");
  const [anonymous, setAnonymous] = useState(survey?.anonymous ?? false);
  const [sample, setSample] = useState(String(survey?.samplePercent ?? 100));
  const [recordTypes, setRecordTypes] = useState<string[]>(survey?.filters.recordTypes ?? []);
  const [groupIds, setGroupIds] = useState<string[]>(survey?.trigger === "Audience" ? survey.audience.groupIds : survey?.filters.groupIds ?? []);
  const [roleKeys, setRoleKeys] = useState<string[]>(survey?.audience.roleKeys ?? []);
  const [frequency, setFrequency] = useState<SurveyFrequency>(survey?.frequency ?? "Once");
  const [interval, setInterval] = useState(String(survey?.interval ?? 1));
  const [expiry, setExpiry] = useState(String(survey?.expiryDays ?? 14));
  const [scoreField, setScoreField] = useState(survey?.scoreField ?? "");
  const [effortField, setEffortField] = useState(survey?.effortField ?? "");
  const [followUp, setFollowUp] = useState(survey?.followUpBelow === null || survey?.followUpBelow === undefined ? "" : String(survey.followUpBelow));
  const form = forms.find((f) => f.id === formId);
  const toggle = (list: string[], value: string, on: boolean) => (on ? [...list, value] : list.filter((v) => v !== value));
  const types = ["Incident", "ServiceRequest", "Complaint", "Inquiry", "Suggestion"];

  return (
    <form className="space-y-5" aria-labelledby={`${id}-heading`} onSubmit={async (e) => {
      e.preventDefault();
      const body: Record<string, unknown> = {
        name: bilingual(name), intro: optionalBilingual(intro), formId, anonymous, samplePercent: Number(sample), expiryDays: Number(expiry),
        scoreField, effortField, frequency, interval: Number(interval),
      };
      if (!survey) body.trigger = trigger;
      if (followUp === "") body.clearFollowUp = true; else body.followUpBelow = Number(followUp);
      if (trigger === "AfterResolution") body.filters = { recordTypes, groupIds };
      else body.audience = { groupIds, roleKeys };
      const saved = await run(() => survey
        ? patchJson<Survey>(`/v1/surveys/${survey.id}`, body, csrfToken, { "If-Match": survey.etag })
        : postJson<Survey>("/v1/surveys", body, csrfToken));
      if (saved) {
        if (survey) router.refresh();
        else router.push(`/settings/surveys/${saved.id}`);
      }
    }}>
      <h2 id={`${id}-heading`} className="text-xl font-bold">{survey ? t("editTitle") : t("newTitle")}</h2>
      {forms.length === 0 && <p role="note" className="rounded-card border border-warn p-(--space-card) bg-surface shadow-card">{t.rich("noForms", { link: (chunks) => <Link href="/settings/forms" className="font-semibold text-brand underline">{chunks}</Link> })}</p>}
      <BilingualInputs id={`${id}-name`} label={t("name")} en={name.en} ar={name.ar} onChange={setName} maxLength={150} />
      <BilingualInputs id={`${id}-intro`} label={t("intro")} en={intro.en} ar={intro.ar} onChange={setIntro} maxLength={2000} />
      <label className="block space-y-1">
        <span className="block font-semibold">{t("form")}</span>
        <select value={formId} onChange={(e) => setFormId(e.target.value)} className={fieldInput} required>
          {forms.map((f) => <option key={f.id} value={f.id}>{textIn(f.name, locale)}</option>)}
        </select>
      </label>
      <fieldset className="space-y-1" disabled={survey !== null}>
        <legend className="font-semibold">{t("trigger")}</legend>
        {(["AfterResolution", "Audience"] as const).map((value) => (
          <label key={value} className="flex items-center gap-2">
            <input type="radio" name={`${id}-trigger`} checked={trigger === value} onChange={() => setTrigger(value)} />
            <span>{t(`triggers.${value}`)}</span>
          </label>
        ))}
      </fieldset>
      {trigger === "AfterResolution" ? (
        <>
          <label className="block max-w-xs space-y-1">
            <span className="block font-semibold">{t("sample")}</span>
            <input type="number" min={1} max={100} value={sample} onChange={(e) => setSample(e.target.value)} className={fieldInput} />
          </label>
          <fieldset className="space-y-1">
            <legend className="font-semibold">{t("recordTypes")}</legend>
            <p className="text-sm text-ink-muted">{t("allIfNone")}</p>
            {types.map((type) => (
              <label key={type} className="flex items-center gap-2">
                <input type="checkbox" checked={recordTypes.includes(type)} onChange={(e) => setRecordTypes(toggle(recordTypes, type, e.target.checked))} />
                <span>{tTypes(type)}</span>
              </label>
            ))}
          </fieldset>
        </>
      ) : (
        <>
          <fieldset className="space-y-1">
            <legend className="font-semibold">{t("roles")}</legend>
            {roles.map((role) => (
              <label key={role.key} className="flex items-center gap-2">
                <input type="checkbox" checked={roleKeys.includes(role.key)} onChange={(e) => setRoleKeys(toggle(roleKeys, role.key, e.target.checked))} />
                <span>{textIn(role.name, locale)}</span>
              </label>
            ))}
          </fieldset>
          <div className="grid gap-4 sm:grid-cols-2">
            <label className="block space-y-1">
              <span className="block font-semibold">{t("frequency")}</span>
              <select value={frequency} onChange={(e) => setFrequency(e.target.value as SurveyFrequency)} className={fieldInput}>
                {surveyFrequencies.map((f) => <option key={f} value={f}>{t(`frequencies.${f}`)}</option>)}
              </select>
            </label>
            {frequency !== "Once" && (
              <label className="block space-y-1">
                <span className="block font-semibold">{t("interval")}</span>
                <input type="number" min={1} max={12} value={interval} onChange={(e) => setInterval(e.target.value)} className={fieldInput} />
              </label>
            )}
          </div>
        </>
      )}
      {groups.length > 0 && (
        <fieldset className="space-y-1">
          <legend className="font-semibold">{trigger === "Audience" ? t("audienceGroups") : t("groups")}</legend>
          {groups.map((g) => (
            <label key={g.id} className="flex items-center gap-2">
              <input type="checkbox" checked={groupIds.includes(g.id)} onChange={(e) => setGroupIds(toggle(groupIds, g.id, e.target.checked))} />
              <span>{textIn(g.name, locale)}</span>
            </label>
          ))}
        </fieldset>
      )}
      <div className="grid gap-4 sm:grid-cols-2">
        <label className="block space-y-1">
          <span className="block font-semibold">{t("scoreField")}</span>
          <select value={scoreField} onChange={(e) => setScoreField(e.target.value)} className={fieldInput}>
            <option value="">{t("none")}</option>
            {(form?.fields ?? []).filter((f) => f.type === "Score").map((f) => <option key={f.key} value={f.key}>{f.key}</option>)}
          </select>
        </label>
        <label className="block space-y-1">
          <span className="block font-semibold">{t("effortField")}</span>
          <select value={effortField} onChange={(e) => setEffortField(e.target.value)} className={fieldInput}>
            <option value="">{t("none")}</option>
            {(form?.fields ?? []).filter((f) => f.type === "Effort").map((f) => <option key={f.key} value={f.key}>{f.key}</option>)}
          </select>
        </label>
        <label className="block space-y-1">
          <span className="block font-semibold">{t("expiry")}</span>
          <input type="number" min={1} max={60} value={expiry} onChange={(e) => setExpiry(e.target.value)} className={fieldInput} />
        </label>
        <label className="block space-y-1">
          <span className="block font-semibold">{t("followUp")}</span>
          <input type="number" min={0} max={10} value={followUp} onChange={(e) => setFollowUp(e.target.value)} className={fieldInput}
            disabled={anonymous || trigger !== "AfterResolution" || !scoreField} />
        </label>
      </div>
      <p className="text-sm text-ink-muted">{t("followUpHelp")}</p>
      <label className="inline-flex items-center gap-2">
        <input type="checkbox" checked={anonymous} onChange={(e) => setAnonymous(e.target.checked)} />
        <span className="font-semibold">{t("anonymous")}</span>
      </label>
      <p className="text-sm text-ink-muted">{t("anonymousHelp")}</p>
      <div className="flex flex-wrap gap-2">
        <button type="submit" className={primaryButton} disabled={busy || !formId || !(name.en.trim() || name.ar.trim())}>{t("save")}</button>
        {survey && (
          <button type="button" className={survey.active ? dangerButton : smallButton} disabled={busy} data-testid="survey-toggle" onClick={async () => {
            if (await run(() => patchJson(`/v1/surveys/${survey.id}`, { active: !survey.active }, csrfToken, { "If-Match": survey.etag }))) router.refresh();
          }}>{survey.active ? t("stop") : t("start")}</button>
        )}
      </div>
      <SaveStatusLine status={status} />
    </form>
  );
}

/** Settings → Surveys: at most one survey per person in a number of days. */
export function SurveySettingsForm({ frequencyDays, csrfToken }: { frequencyDays: number; csrfToken: string }) {
  const t = useTranslations("surveys.settings");
  const router = useRouter();
  const id = useId();
  const { status, run, busy } = useSaver();
  const [days, setDays] = useState(String(frequencyDays));
  return (
    <form className="space-y-3" aria-labelledby={`${id}-heading`} onSubmit={async (e) => {
      e.preventDefault();
      if (await run(() => putJson("/v1/settings/surveys", { frequencyDays: Number(days) }, csrfToken))) router.refresh();
    }}>
      <h2 id={`${id}-heading`} className="text-xl font-bold">{t("heading")}</h2>
      <div className="max-w-xs space-y-1">
        <label className="block space-y-1">
          <span className="block font-semibold">{t("frequencyDays")}</span>
          <input type="number" min={1} max={365} value={days} onChange={(e) => setDays(e.target.value)} className={fieldInput} aria-describedby={`${id}-help`} />
        </label>
        <p id={`${id}-help`} className="text-sm text-ink-muted">{t("frequencyDaysHelp")}</p>
      </div>
      <button type="submit" className={primaryButton} disabled={busy}>{t("save")}</button>
      <SaveStatusLine status={status} />
    </form>
  );
}

/** Settings → Experience targets (task P3, xla.manage): add, change and remove XLAs. */
export function ExperienceTargetsEditor({ targets, surveys, csrfToken }: { targets: ExperienceTarget[]; surveys: Choice[]; csrfToken: string }) {
  const confirm = useConfirm();
  const t = useTranslations("surveys.targets");
  const locale = useLocale() as Locale;
  const router = useRouter();
  const id = useId();
  const { status, run, busy } = useSaver();
  const [name, setName] = useState({ en: "", ar: "" });
  const [metric, setMetric] = useState<ExperienceMetric>("Happiness");
  const [surveyId, setSurveyId] = useState(surveys[0]?.id ?? "");
  const [target, setTarget] = useState("75");
  const [period, setPeriod] = useState<"Month" | "Quarter">("Month");
  const needsSurvey = metric === "SurveyScore" || metric === "Effort";
  return (
    <div className="space-y-6">
      {targets.length === 0 ? <p>{t("empty")}</p> : (
        <ul className="space-y-2" data-testid="xla-list">
          {targets.map((x) => (
            <li key={x.id} className="flex flex-wrap items-center justify-between gap-2 rounded-card border border-line p-(--space-card) bg-surface shadow-card">
              <div>
                <p className="font-semibold" dir="auto">{textIn(x.name, locale)}</p>
                <p className="text-sm">
                  {t(`metrics.${x.metric}`)} · {t(x.higherIsBetter ? "atLeast" : "atMost", { value: isAverage(x.metric) ? String(x.target) : `${x.target} %` })} · {t(`periods.${x.period}`)}
                  {x.surveyName && <> · <span dir="auto">{textIn(x.surveyName, locale)}</span></>}
                  {!x.active && <> · {t("inactive")}</>}
                </p>
              </div>
              <button type="button" className={smallButton} disabled={busy} aria-label={t("remove", { name: textIn(x.name, locale) })}
                onClick={async () => { if (await confirm({ title: t("removeShort") })) (async () => { if (await run(async () => { await deleteRequest(`/v1/experience-targets/${x.id}`, csrfToken); return true; })) router.refresh(); })(); }}>
                {t("removeShort")}
              </button>
            </li>
          ))}
        </ul>
      )}
      <form className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card" aria-labelledby={`${id}-heading`} onSubmit={async (e) => {
        e.preventDefault();
        const created = await run(() => postJson("/v1/experience-targets", {
          name: bilingual(name), metric, surveyId: needsSurvey ? surveyId : undefined, target: Number(target), period,
        }, csrfToken));
        if (created) {
          setName({ en: "", ar: "" });
          router.refresh();
        }
      }}>
        <h2 id={`${id}-heading`} className="text-xl font-bold">{t("add")}</h2>
        <BilingualInputs id={`${id}-name`} label={t("name")} en={name.en} ar={name.ar} onChange={setName} maxLength={150} />
        <div className="grid gap-4 sm:grid-cols-2">
          <label className="block space-y-1">
            <span className="block font-semibold">{t("metric")}</span>
            <select value={metric} onChange={(e) => { const m = e.target.value as ExperienceMetric; setMetric(m); setTarget(String(Math.min(Number(target), maxTarget(m)))); }} className={fieldInput}>
              {experienceMetrics.map((m) => <option key={m} value={m}>{t(`metrics.${m}`)}</option>)}
            </select>
          </label>
          {needsSurvey && (
            <label className="block space-y-1">
              <span className="block font-semibold">{t("survey")}</span>
              <select value={surveyId} onChange={(e) => setSurveyId(e.target.value)} className={fieldInput} required>
                {surveys.map((s) => <option key={s.id} value={s.id}>{textIn(s.name, locale)}</option>)}
              </select>
            </label>
          )}
          <label className="block space-y-1">
            <span className="block font-semibold">{t(metric === "Effort" || metric === "ReopenRate" ? "targetAtMost" : "targetAtLeast")}</span>
            <input type="number" min={metric === "Effort" ? 1 : 0} max={maxTarget(metric)} step={isAverage(metric) ? 0.1 : 1} value={target}
              onChange={(e) => setTarget(e.target.value)} className={fieldInput} />
          </label>
          <label className="block space-y-1">
            <span className="block font-semibold">{t("period")}</span>
            <select value={period} onChange={(e) => setPeriod(e.target.value as "Month" | "Quarter")} className={fieldInput}>
              <option value="Month">{t("periods.Month")}</option>
              <option value="Quarter">{t("periods.Quarter")}</option>
            </select>
          </label>
        </div>
        <p className="text-sm text-ink-muted">{t(`help.${metric}`)}</p>
        <button type="submit" className={primaryButton} disabled={busy || !(name.en.trim() || name.ar.trim()) || (needsSurvey && !surveyId)}>{t("addSubmit")}</button>
        <SaveStatusLine status={status} />
      </form>
    </div>
  );
}
