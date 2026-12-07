"use client";

import { useId, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { BilingualInputs, primaryButton, SaveStatusLine, smallButton, useSaver } from "@/components/directory/common";
import { fieldInput } from "@/components/forms/ui";
import { useRouter } from "@/i18n/navigation";
import { patchJson, postJson, putJson } from "@/lib/client-api";
import type { Locale } from "@/lib/incidents";
import {
  entryKey, reviewActionKinds, reviewSections, textIn,
  type Review, type ReviewAction, type ReviewActionKind, type ReviewSettings, type TimelineEntry,
} from "@/lib/reviews";

const textArea = `${fieldInput} min-h-24`;
type Pair = { en: string; ar: string };
const pair = (v: { en: string | null; ar: string | null } | null | undefined): Pair => ({ en: v?.en ?? "", ar: v?.ar ?? "" });
const bilingual = (v: Pair) => ({ en: v.en.trim() || null, ar: v.ar.trim() || null });

/** Two labelled text areas, English left to right and Arabic right to left. */
function BilingualAreas({ id, label, value, onChange, maxLength, rows = 4 }: {
  id: string; label: string; value: Pair; onChange: (v: Pair) => void; maxLength: number; rows?: number;
}) {
  const t = useTranslations("directory");
  return (
    <fieldset className="grid gap-2 sm:grid-cols-2">
      <legend className="font-semibold">{label}</legend>
      <label className="block space-y-1">
        <span className="block text-sm">{t("inEnglish")}</span>
        <textarea id={`${id}-en`} lang="en" dir="ltr" rows={rows} maxLength={maxLength} value={value.en} onChange={(e) => onChange({ ...value, en: e.target.value })} className={textArea} />
      </label>
      <label className="block space-y-1">
        <span className="block text-sm">{t("inArabic")}</span>
        <textarea id={`${id}-ar`} lang="ar" dir="rtl" rows={rows} maxLength={maxLength} value={value.ar} onChange={(e) => onChange({ ...value, ar: e.target.value })} className={textArea} />
      </label>
    </fieldset>
  );
}

/** "Start the review" on a resolved major incident or P1 (incidents.major). */
export function StartReviewButton({ incidentId, csrfToken }: { incidentId: string; csrfToken: string }) {
  const t = useTranslations("reviews");
  const router = useRouter();
  const { status, run, busy } = useSaver();
  return (
    <div className="space-y-1">
      <button type="button" className={primaryButton} disabled={busy} data-testid="start-review" onClick={async () => {
        const created = await run(() => postJson<Review>("/v1/incident-reviews", { incidentId }, csrfToken));
        if (created) router.push(`/reviews/${created.review.id}`);
      }}>{t("start")}</button>
      <SaveStatusLine status={status} />
    </div>
  );
}

/**
 * The draft's editor (task P1, incidents.major): the texts in both languages, the AI draft in
 * either language when the feature is on, building the timeline again, hiding timeline entries,
 * and sending the review for approval.
 */
export function ReviewEditor({ review, csrfToken, aiAvailable }: { review: Review; csrfToken: string; aiAvailable: boolean }) {
  const t = useTranslations("reviews");
  const router = useRouter();
  const id = useId();
  const { status, run, busy } = useSaver();
  const [title, setTitle] = useState(pair(review.review.title));
  const [texts, setTexts] = useState<Record<(typeof reviewSections)[number], Pair>>(Object.fromEntries(reviewSections.map((s) => [s, pair(review[s])])) as Record<(typeof reviewSections)[number], Pair>);
  const [hidden, setHidden] = useState<Record<string, boolean>>(Object.fromEntries(review.timeline.map((e) => [e.ref, !!e.hidden])));
  const headers = { "If-Match": review.etag };
  const save = () => run(() => patchJson<Review>(`/v1/incident-reviews/${review.review.id}`, {
    title: bilingual(title),
    ...Object.fromEntries(reviewSections.map((s) => [s, bilingual(texts[s])])),
    timeline: review.timeline.filter((e) => !!e.hidden !== hidden[e.ref]).map((e) => ({ ref: e.ref, hidden: hidden[e.ref] })),
  }, csrfToken, headers));
  const other = review.review.language === "ar" ? "en" : "ar";

  return (
    <form className="space-y-4 rounded-card border border-line p-(--space-card) bg-surface shadow-card" aria-labelledby={`${id}-heading`} onSubmit={async (e) => {
      e.preventDefault();
      if (await save()) router.refresh();
    }}>
      <h2 id={`${id}-heading`} className="text-xl font-bold">{t("editHeading")}</h2>
      <div className="flex flex-wrap gap-2">
        {aiAvailable ? (
          <>
            <button type="button" className={smallButton} disabled={busy} data-testid="draft-ai" onClick={async () => {
              if (await run(() => postJson(`/v1/incident-reviews/${review.review.id}/draft`, { language: review.review.language }, csrfToken, headers))) router.refresh();
            }}>{t("draftWithAi", { language: t(`languages.${review.review.language}`) })}</button>
            <button type="button" className={smallButton} disabled={busy} onClick={async () => {
              if (await run(() => postJson(`/v1/incident-reviews/${review.review.id}/draft`, { language: other }, csrfToken, headers))) router.refresh();
            }}>{t("draftWithAi", { language: t(`languages.${other}`) })}</button>
          </>
        ) : <p className="text-sm text-ink-muted">{t("aiOff")}</p>}
        <button type="button" className={smallButton} disabled={busy} onClick={async () => {
          if (await run(() => postJson(`/v1/incident-reviews/${review.review.id}/timeline`, {}, csrfToken, headers))) router.refresh();
        }}>{t("rebuild")}</button>
      </div>
      <p className="text-sm text-ink-muted">{t("draftHelp")}</p>
      <BilingualInputs id={`${id}-title`} label={t("reviewTitle")} en={title.en} ar={title.ar} onChange={setTitle} maxLength={300} />
      {reviewSections.map((s) => (
        <BilingualAreas key={s} id={`${id}-${s}`} label={t(`sections.${s}`)} value={texts[s]} onChange={(v) => setTexts({ ...texts, [s]: v })} maxLength={10000} />
      ))}
      {review.timeline.length > 0 && (
        <fieldset className="space-y-1">
          <legend className="font-semibold">{t("hideEntries")}</legend>
          <ul className="max-h-64 space-y-1 overflow-y-auto">
            {review.timeline.map((e) => (
              <li key={e.ref}>
                <label className="inline-flex items-start gap-2">
                  <input type="checkbox" className="mt-1" checked={hidden[e.ref]} onChange={(ev) => setHidden({ ...hidden, [e.ref]: ev.target.checked })} />
                  <span><span className="font-mono" dir="ltr">{e.ref}</span> <EntryText entry={e} /></span>
                </label>
              </li>
            ))}
          </ul>
        </fieldset>
      )}
      <div className="flex flex-wrap gap-2">
        <button type="submit" className={smallButton} disabled={busy || !(title.en.trim() || title.ar.trim())}>{t("save")}</button>
        <button type="button" className={primaryButton} disabled={busy || !(texts.summary.en.trim() || texts.summary.ar.trim())} data-testid="submit-review" onClick={async () => {
          const saved = await save();
          if (saved && await run(() => postJson(`/v1/incident-reviews/${review.review.id}/submit`, {}, csrfToken, { "If-Match": saved.etag }))) router.refresh();
        }}>{t("submit")}</button>
      </div>
      <SaveStatusLine status={status} />
    </form>
  );
}

/** What a timeline entry says, in the page's language. */
export function EntryText({ entry }: { entry: TimelineEntry }) {
  const t = useTranslations("reviews");
  const tStates = useTranslations("incidents.states");
  const detail = entry.kind === "state" && entry.detail ? tStates(entry.detail) : entry.detail ?? "";
  return <span dir="auto">{t(`entries.${entryKey(entry)}`, { detail })}</span>;
}

/** Approve, or send back with a reason (incidents.major; four-eyes unless the tenant allows the author). */
export function ReviewApproval({ review, csrfToken }: { review: Review; csrfToken: string }) {
  const t = useTranslations("reviews");
  const router = useRouter();
  const id = useId();
  const { status, run, busy } = useSaver();
  const [reason, setReason] = useState("");
  const headers = { "If-Match": review.etag };
  return (
    <section aria-labelledby={`${id}-heading`} className="space-y-3 rounded-card border border-line p-(--space-card) bg-surface shadow-card">
      <h2 id={`${id}-heading`} className="text-xl font-bold">{t("approvalHeading")}</h2>
      <button type="button" className={primaryButton} disabled={busy} data-testid="approve-review" onClick={async () => {
        if (await run(() => postJson(`/v1/incident-reviews/${review.review.id}/approve`, {}, csrfToken, headers))) router.refresh();
      }}>{t("approve")}</button>
      <label className="block space-y-1">
        <span className="block font-semibold">{t("returnReason")}</span>
        <textarea value={reason} onChange={(e) => setReason(e.target.value)} maxLength={2000} rows={2} dir="auto" className={textArea} />
      </label>
      <button type="button" className={smallButton} disabled={busy || !reason.trim()} onClick={async () => {
        if (await run(() => postJson(`/v1/incident-reviews/${review.review.id}/return`, { reason: reason.trim() }, csrfToken, headers))) router.refresh();
      }}>{t("return")}</button>
      <SaveStatusLine status={status} />
    </section>
  );
}

/** One proposed action item: what it becomes, its owner group and due date, then raise or dismiss it. */
function ProposedAction({ reviewId, action, groups, csrfToken }: {
  reviewId: string; action: ReviewAction; groups: { id: string; name: { en: string | null; ar: string | null } }[]; csrfToken: string;
}) {
  const t = useTranslations("reviews");
  const locale = useLocale() as Locale;
  const router = useRouter();
  const id = useId();
  const { status, run, busy } = useSaver();
  const [kind, setKind] = useState<ReviewActionKind>(action.kind);
  const [group, setGroup] = useState(action.ownerGroup?.id ?? "");
  const [due, setDue] = useState(action.dueDate ?? "");
  const update = () => patchJson(`/v1/incident-reviews/${reviewId}/actions/${action.id}`,
    { kind, ...(group ? { ownerGroupId: group } : { clearOwnerGroup: true }), ...(due ? { dueDate: due } : { clearDueDate: true }) }, csrfToken);
  return (
    <div className="space-y-2" role="group" aria-labelledby={`${id}-title`}>
      <p id={`${id}-title`} className="font-semibold" dir="auto">{textIn(action.title, locale)}</p>
      <div className="grid gap-2 sm:grid-cols-3">
        <label className="block space-y-1">
          <span className="block text-sm">{t("becomes")}</span>
          <select value={kind} onChange={(e) => setKind(e.target.value as ReviewActionKind)} className={fieldInput}>
            {reviewActionKinds.map((k) => <option key={k} value={k}>{t(`kinds.${k}`)}</option>)}
          </select>
        </label>
        <label className="block space-y-1">
          <span className="block text-sm">{t("ownerGroup")}</span>
          <select value={group} onChange={(e) => setGroup(e.target.value)} className={fieldInput}>
            <option value="">{t("noGroup")}</option>
            {groups.map((g) => <option key={g.id} value={g.id}>{textIn(g.name, locale)}</option>)}
          </select>
        </label>
        <label className="block space-y-1">
          <span className="block text-sm">{t("dueDate")}</span>
          <input type="date" value={due} onChange={(e) => setDue(e.target.value)} className={fieldInput} />
        </label>
      </div>
      <div className="flex flex-wrap gap-2">
        <button type="button" className={smallButton} disabled={busy || (kind === "Task" && !group)} data-testid={`raise-${action.position}`} onClick={async () => {
          if (await run(async () => { await update(); return postJson(`/v1/incident-reviews/${reviewId}/actions/${action.id}/raise`, {}, csrfToken); })) router.refresh();
        }}>{t(`raiseAs.${kind}`)}</button>
        <button type="button" className={smallButton} disabled={busy} onClick={async () => {
          if (await run(() => patchJson(`/v1/incident-reviews/${reviewId}/actions/${action.id}`, { dismiss: true }, csrfToken))) router.refresh();
        }}>{t("dismiss")}</button>
      </div>
      {kind === "Task" && !group && <p className="text-sm text-ink-muted">{t("taskNeedsGroup")}</p>}
      <SaveStatusLine status={status} />
    </div>
  );
}

/** The proposed action items to raise and a form to add one (incidents.major). */
export function ReviewActions({ review, groups, csrfToken }: {
  review: Review; groups: { id: string; name: { en: string | null; ar: string | null } }[]; csrfToken: string;
}) {
  const t = useTranslations("reviews");
  const router = useRouter();
  const id = useId();
  const { status, run, busy } = useSaver();
  const [title, setTitle] = useState({ en: "", ar: "" });
  const proposed = review.actions.filter((a) => a.state === "Proposed");
  return (
    <section aria-labelledby={`${id}-heading`} className="space-y-4 rounded-card border border-line p-(--space-card) bg-surface shadow-card">
      <h2 id={`${id}-heading`} className="text-xl font-bold">{t("followUp")}</h2>
      {proposed.length === 0 ? <p>{t("noProposed")}</p> : (
        <ul className="space-y-4">
          {proposed.map((a) => <li key={a.id}><ProposedAction reviewId={review.review.id} action={a} groups={groups} csrfToken={csrfToken} /></li>)}
        </ul>
      )}
      <form className="space-y-2" onSubmit={async (e) => {
        e.preventDefault();
        if (await run(() => postJson(`/v1/incident-reviews/${review.review.id}/actions`, { title: bilingual(title) }, csrfToken))) {
          setTitle({ en: "", ar: "" });
          router.refresh();
        }
      }}>
        <BilingualInputs id={`${id}-new`} label={t("newAction")} en={title.en} ar={title.ar} onChange={setTitle} maxLength={300} />
        <button type="submit" className={smallButton} disabled={busy || !(title.en.trim() || title.ar.trim())}>{t("addAction")}</button>
      </form>
      <SaveStatusLine status={status} />
    </section>
  );
}

/** Settings → Post-incident reviews (settings.manage): offered or required, self-approval and the number prefix. */
export function ReviewSettingsForm({ value, csrfToken }: { value: ReviewSettings; csrfToken: string }) {
  const t = useTranslations("reviews.settings");
  const router = useRouter();
  const id = useId();
  const { status, run, busy } = useSaver();
  const [mode, setMode] = useState(value.mode);
  const [self, setSelf] = useState(value.selfApproval);
  const [prefix, setPrefix] = useState(value.numberPrefix);
  return (
    <form className="space-y-4" aria-labelledby={`${id}-heading`} onSubmit={async (e) => {
      e.preventDefault();
      if (await run(() => putJson("/v1/settings/reviews", { mode, selfApproval: self, numberPrefix: prefix.trim() }, csrfToken))) router.refresh();
    }}>
      <h2 id={`${id}-heading`} className="sr-only">{t("heading")}</h2>
      <fieldset className="space-y-2">
        <legend className="font-semibold">{t("mode")}</legend>
        {(["Offered", "Required"] as const).map((m) => (
          <label key={m} className="flex items-start gap-2">
            <input type="radio" name={`${id}-mode`} className="mt-1" checked={mode === m} onChange={() => setMode(m)} />
            <span><span className="font-semibold">{t(`modes.${m}`)}</span><span className="block text-sm text-ink-muted">{t(`modeHelp.${m}`)}</span></span>
          </label>
        ))}
      </fieldset>
      <label className="flex items-start gap-2">
        <input type="checkbox" className="mt-1" checked={self} onChange={(e) => setSelf(e.target.checked)} />
        <span><span className="font-semibold">{t("selfApproval")}</span><span className="block text-sm text-ink-muted">{t("selfApprovalHelp")}</span></span>
      </label>
      <div className="max-w-xs space-y-1">
        <label className="block space-y-1">
          <span className="block font-semibold">{t("numberPrefix")}</span>
          <input value={prefix} onChange={(e) => setPrefix(e.target.value.toUpperCase())} maxLength={10} pattern="[A-Z]{2,10}" dir="ltr" className={fieldInput} aria-describedby={`${id}-prefix-help`} />
        </label>
        <p id={`${id}-prefix-help`} className="text-sm text-ink-muted">{t("numberPrefixHelp")}</p>
      </div>
      <button type="submit" className={primaryButton} disabled={busy}>{t("save")}</button>
      <SaveStatusLine status={status} />
    </form>
  );
}
