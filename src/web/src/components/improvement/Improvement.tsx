"use client";

import { useId, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { BilingualInputs, primaryButton, SaveStatusLine, smallButton, useSaver } from "@/components/directory/common";
import { fieldInput } from "@/components/forms/ui";
import { Link, useRouter } from "@/i18n/navigation";
import { deleteRequest, patchJson, postJson, putJson } from "@/lib/client-api";
import type { Locale } from "@/lib/incidents";
import {
  textIn, type ImprovementItem, type ImprovementStatus, type VoiceTheme, type VoiceThemeDetail, type VoiceThemeRun, type VoiceThemeSettings,
} from "@/lib/improvement";
import { useConfirm } from "@/components/ui/useConfirm";

const textArea = `${fieldInput} min-h-20`;

/** A bilingual long text: two labelled text areas, each in its own direction. */
function BilingualAreas({ id, label, value, onChange, maxLength }: {
  id: string; label: string; value: { en: string; ar: string }; onChange: (v: { en: string; ar: string }) => void; maxLength: number;
}) {
  const t = useTranslations("directory");
  return (
    <fieldset className="grid gap-2 sm:grid-cols-2">
      <legend className="font-semibold">{label}</legend>
      <label className="block space-y-1">
        <span className="block text-sm">{t("inEnglish")}</span>
        <textarea id={`${id}-en`} lang="en" dir="ltr" rows={3} maxLength={maxLength} value={value.en} onChange={(e) => onChange({ ...value, en: e.target.value })} className={textArea} />
      </label>
      <label className="block space-y-1">
        <span className="block text-sm">{t("inArabic")}</span>
        <textarea id={`${id}-ar`} lang="ar" dir="rtl" rows={3} maxLength={maxLength} value={value.ar} onChange={(e) => onChange({ ...value, ar: e.target.value })} className={textArea} />
      </label>
    </fieldset>
  );
}

const bilingual = (v: { en: string; ar: string }) => ({ en: v.en.trim() || null, ar: v.ar.trim() || null });
/** An optional text: left out when empty in both languages (the API refuses an empty bilingual value). */
const optionalBilingual = (v: { en: string; ar: string }) => (v.en.trim() || v.ar.trim() ? bilingual(v) : undefined);
const fromText = (v: { en: string | null; ar: string | null } | null | undefined) => ({ en: v?.en ?? "", ar: v?.ar ?? "" });

/** "Look now": looks for themes at once and reloads the list. */
export function DetectThemesButton({ csrfToken }: { csrfToken: string }) {
  const t = useTranslations("improvement.themes");
  const router = useRouter();
  const { status, run, busy } = useSaver();
  const [result, setResult] = useState<VoiceThemeRun | null>(null);
  return (
    <div className="space-y-1">
      <button type="button" className={smallButton} disabled={busy} onClick={async () => {
        const found = await run(() => postJson<VoiceThemeRun>("/v1/voice-themes/detect", {}, csrfToken));
        if (found) {
          setResult(found);
          router.refresh();
        }
      }}>{t("detectNow")}</button>
      {result ? (
        <p role="status" aria-live="polite">
          {result.skipped === "ai-off" ? t("aiOff") : result.skipped === "off" ? t("themesOff") : result.skipped === "limit-reached" ? t("limitReached")
            : t("detected", { made: result.made, joined: result.joined })}
        </p>
      ) : <SaveStatusLine status={status} />}
    </div>
  );
}

/**
 * The actions on an open theme (task P2, improvement.manage): rename in both languages, split chosen
 * records into a new theme, merge into another open theme, dismiss with a reason, and add an item
 * to the register from it.
 */
export function ThemeActions({ detail, others, csrfToken }: { detail: VoiceThemeDetail; others: VoiceTheme[]; csrfToken: string }) {
  const t = useTranslations("improvement.themes");
  const locale = useLocale() as Locale;
  const router = useRouter();
  const id = useId();
  const theme = detail.theme;
  const { status, run, busy } = useSaver();
  const [title, setTitle] = useState(fromText(theme.title));
  const [description, setDescription] = useState(fromText(theme.description));
  const [splitTitle, setSplitTitle] = useState({ en: "", ar: "" });
  const [chosen, setChosen] = useState<string[]>([]);
  const [into, setInto] = useState("");
  const [reason, setReason] = useState("");
  const headers = { "If-Match": theme.etag };

  return (
    <div className="space-y-6">
      <form className="space-y-3 rounded-card border border-line p-(--space-card) bg-surface shadow-card" aria-labelledby={`${id}-rename`} onSubmit={async (e) => {
        e.preventDefault();
        if (await run(() => patchJson(`/v1/voice-themes/${theme.id}`, { title: bilingual(title), description: bilingual(description) }, csrfToken, headers))) router.refresh();
      }}>
        <h2 id={`${id}-rename`} className="text-xl font-bold">{t("rename")}</h2>
        <BilingualInputs id={`${id}-title`} label={t("themeTitle")} en={title.en} ar={title.ar} onChange={setTitle} maxLength={300} />
        <BilingualAreas id={`${id}-description`} label={t("themeDescription")} value={description} onChange={setDescription} maxLength={2000} />
        <p className="text-sm text-ink-muted">{t("renameHelp")}</p>
        <button type="submit" className={primaryButton} disabled={busy || !(title.en.trim() || title.ar.trim())}>{t("save")}</button>
      </form>

      <div className="flex flex-wrap gap-3">
        <Link href={`/improvement/new?themeId=${theme.id}`} className={primaryButton} data-testid="theme-to-register">{t("toRegister")}</Link>
      </div>

      {detail.records && detail.records.length > 1 && (
        <form className="space-y-3 rounded-card border border-line p-(--space-card) bg-surface shadow-card" aria-labelledby={`${id}-split`} onSubmit={async (e) => {
          e.preventDefault();
          const created = await run(() => postJson<VoiceThemeDetail>(`/v1/voice-themes/${theme.id}/split`, { ticketIds: chosen, title: bilingual(splitTitle) }, csrfToken, headers));
          if (created) router.push(`/improvement/themes/${created.theme.id}`);
        }}>
          <h2 id={`${id}-split`} className="text-xl font-bold">{t("split")}</h2>
          <p className="text-sm text-ink-muted">{t("splitHelp")}</p>
          <fieldset>
            <legend className="font-semibold">{t("splitRecords")}</legend>
            <ul className="space-y-1">
              {detail.records.map((r) => (
                <li key={r.id}>
                  <label className="inline-flex items-start gap-2">
                    <input type="checkbox" className="mt-1" checked={chosen.includes(r.id)}
                      onChange={(e) => setChosen(e.target.checked ? [...chosen, r.id] : chosen.filter((c) => c !== r.id))} />
                    <span><span className="font-mono" dir="ltr">{r.number}</span> <span dir="auto">{r.title}</span></span>
                  </label>
                </li>
              ))}
            </ul>
          </fieldset>
          <BilingualInputs id={`${id}-split-title`} label={t("newThemeTitle")} en={splitTitle.en} ar={splitTitle.ar} onChange={setSplitTitle} maxLength={300} />
          <button type="submit" className={smallButton} disabled={busy || chosen.length === 0 || chosen.length === detail.records.length || !(splitTitle.en.trim() || splitTitle.ar.trim())}>
            {t("splitSubmit")}
          </button>
        </form>
      )}

      {others.length > 0 && (
        <form className="space-y-3 rounded-card border border-line p-(--space-card) bg-surface shadow-card" aria-labelledby={`${id}-merge`} onSubmit={async (e) => {
          e.preventDefault();
          if (await run(() => postJson(`/v1/voice-themes/${theme.id}/merge`, { intoId: into }, csrfToken, headers))) router.push(`/improvement/themes/${into}`);
        }}>
          <h2 id={`${id}-merge`} className="text-xl font-bold">{t("merge")}</h2>
          <label className="block space-y-1">
            <span className="block font-semibold">{t("mergeInto")}</span>
            <select value={into} onChange={(e) => setInto(e.target.value)} className={fieldInput} required>
              <option value="">{t("chooseTheme")}</option>
              {others.map((o) => <option key={o.id} value={o.id}>{textIn(o.title, locale)}</option>)}
            </select>
          </label>
          <p className="text-sm text-ink-muted">{t("mergeHelp")}</p>
          <button type="submit" className={smallButton} disabled={busy || !into}>{t("mergeSubmit")}</button>
        </form>
      )}

      <form className="space-y-3 rounded-card border border-line p-(--space-card) bg-surface shadow-card" aria-labelledby={`${id}-dismiss`} onSubmit={async (e) => {
        e.preventDefault();
        if (await run(() => postJson(`/v1/voice-themes/${theme.id}/dismiss`, { reason: reason.trim() }, csrfToken, headers))) router.push("/improvement/themes");
      }}>
        <h2 id={`${id}-dismiss`} className="text-xl font-bold">{t("dismiss")}</h2>
        <label className="block space-y-1">
          <span className="block font-semibold">{t("dismissReason")}</span>
          <textarea value={reason} onChange={(e) => setReason(e.target.value)} required maxLength={2000} rows={2} dir="auto" className={textArea} />
        </label>
        <p className="text-sm text-ink-muted">{t("dismissHelp")}</p>
        <button type="submit" className={smallButton} disabled={busy || !reason.trim()}>{t("dismissSubmit")}</button>
      </form>
      <SaveStatusLine status={status} />
    </div>
  );
}

/** A new improvement item, optionally from a theme (task P2). */
export function NewImprovementItemForm({ csrfToken, theme, groups }: {
  csrfToken: string; theme: { id: string; title: { en: string | null; ar: string | null } } | null; groups: { id: string; name: { en: string | null; ar: string | null } }[];
}) {
  const t = useTranslations("improvement.register");
  const locale = useLocale() as Locale;
  const router = useRouter();
  const id = useId();
  const { status, run, busy } = useSaver();
  const [title, setTitle] = useState(fromText(theme?.title));
  const [description, setDescription] = useState({ en: "", ar: "" });
  const [benefit, setBenefit] = useState({ en: "", ar: "" });
  const [groupId, setGroupId] = useState("");
  const [target, setTarget] = useState("");
  return (
    <form className="space-y-4" aria-labelledby={`${id}-heading`} onSubmit={async (e) => {
      e.preventDefault();
      const created = await run(() => postJson<ImprovementItem>("/v1/improvement-items", {
        title: bilingual(title), description: optionalBilingual(description), benefitExpected: optionalBilingual(benefit), themeId: theme?.id,
        ownerGroupId: groupId || undefined, targetDate: target || undefined,
      }, csrfToken));
      if (created) router.push(`/improvement/${created.id}`);
    }}>
      <h2 id={`${id}-heading`} className="sr-only">{t("newTitle")}</h2>
      {theme && <p>{t("fromTheme")} <Link href={`/improvement/themes/${theme.id}`} className="font-semibold text-brand underline-offset-4 hover:underline">{textIn(theme.title, locale)}</Link></p>}
      <BilingualInputs id={`${id}-title`} label={t("itemTitle")} en={title.en} ar={title.ar} onChange={setTitle} maxLength={300} />
      <BilingualAreas id={`${id}-description`} label={t("description")} value={description} onChange={setDescription} maxLength={2000} />
      <BilingualAreas id={`${id}-benefit`} label={t("benefitExpected")} value={benefit} onChange={setBenefit} maxLength={2000} />
      <div className="grid gap-4 sm:grid-cols-2">
        <label className="block space-y-1">
          <span className="block font-semibold">{t("ownerGroup")}</span>
          <select value={groupId} onChange={(e) => setGroupId(e.target.value)} className={fieldInput}>
            <option value="">{t("noGroup")}</option>
            {groups.map((g) => <option key={g.id} value={g.id}>{textIn(g.name, locale)}</option>)}
          </select>
        </label>
        <label className="block space-y-1">
          <span className="block font-semibold">{t("targetDate")}</span>
          <input type="date" value={target} onChange={(e) => setTarget(e.target.value)} className={fieldInput} />
        </label>
      </div>
      <p className="text-sm text-ink-muted">{t("ownerHelp")}</p>
      <button type="submit" className={primaryButton} disabled={busy || !(title.en.trim() || title.ar.trim())}>{t("create")}</button>
      <SaveStatusLine status={status} />
    </form>
  );
}

/**
 * An item's actions (task P2, improvement.manage): its next statuses (rejecting asks for a reason,
 * done asks for the benefit achieved, which submitters of linked suggestions are told), changes
 * to the owner, target date and benefits, and links to records by number.
 */
export function ImprovementItemActions({ item, csrfToken, meId }: { item: ImprovementItem; csrfToken: string; meId: string | null }) {
  const t = useTranslations("improvement.register");
  const router = useRouter();
  const id = useId();
  const { status, run, busy } = useSaver();
  const [reason, setReason] = useState("");
  const [achieved, setAchieved] = useState(fromText(item.benefitAchieved));
  const [target, setTarget] = useState(item.targetDate ?? "");
  const [number, setNumber] = useState("");
  const headers = { "If-Match": item.etag };
  const move = async (to: ImprovementStatus) => {
    const body: Record<string, unknown> = { status: to };
    if (to === "Rejected") body.reason = reason.trim();
    if (to === "Done") body.benefitAchieved = bilingual(achieved);
    if (await run(() => postJson(`/v1/improvement-items/${item.id}/transitions`, body, csrfToken, headers))) router.refresh();
  };
  return (
    <div className="space-y-6">
      <section aria-labelledby={`${id}-status`} className="space-y-3 rounded-card border border-line p-(--space-card) bg-surface shadow-card">
        <h2 id={`${id}-status`} className="text-xl font-bold">{t("changeStatus")}</h2>
        {item.nextStatuses.includes("Done") && (
          <BilingualAreas id={`${id}-achieved`} label={t("benefitAchieved")} value={achieved} onChange={setAchieved} maxLength={2000} />
        )}
        {item.nextStatuses.includes("Done") && <p className="text-sm text-ink-muted">{t("doneHelp")}</p>}
        {item.nextStatuses.includes("Rejected") && (
          <label className="block space-y-1">
            <span className="block font-semibold">{t("rejectReason")}</span>
            <textarea value={reason} onChange={(e) => setReason(e.target.value)} maxLength={2000} rows={2} dir="auto" className={textArea} />
          </label>
        )}
        <div className="flex flex-wrap gap-2">
          {item.nextStatuses.map((s) => (
            <button key={s} type="button" className={s === "Done" || s === "Approved" ? primaryButton : smallButton} data-testid={`move-${s}`}
              disabled={busy || (s === "Rejected" && !reason.trim())} onClick={() => void move(s)}>
              {t(`moveTo.${s}`)}
            </button>
          ))}
        </div>
      </section>

      <form className="space-y-3 rounded-card border border-line p-(--space-card) bg-surface shadow-card" aria-labelledby={`${id}-owner`} onSubmit={async (e) => {
        e.preventDefault();
        if (await run(() => patchJson(`/v1/improvement-items/${item.id}`, target ? { targetDate: target } : { clearTargetDate: true }, csrfToken, headers))) router.refresh();
      }}>
        <h2 id={`${id}-owner`} className="text-xl font-bold">{t("ownerAndTarget")}</h2>
        <label className="block space-y-1">
          <span className="block font-semibold">{t("targetDate")}</span>
          <input type="date" value={target} onChange={(e) => setTarget(e.target.value)} className={fieldInput} />
        </label>
        <div className="flex flex-wrap gap-2">
          <button type="submit" className={smallButton} disabled={busy}>{t("saveTarget")}</button>
          {meId && item.owner?.id !== meId && (
            <button type="button" className={smallButton} disabled={busy}
              onClick={async () => { if (await run(() => patchJson(`/v1/improvement-items/${item.id}`, { ownerId: meId }, csrfToken, headers))) router.refresh(); }}>
              {t("takeOwnership")}
            </button>
          )}
        </div>
      </form>

      <form className="space-y-3 rounded-card border border-line p-(--space-card) bg-surface shadow-card" aria-labelledby={`${id}-link`} onSubmit={async (e) => {
        e.preventDefault();
        if (await run(() => postJson(`/v1/improvement-items/${item.id}/links`, { number: number.trim() }, csrfToken, headers))) {
          setNumber("");
          router.refresh();
        }
      }}>
        <h2 id={`${id}-link`} className="text-xl font-bold">{t("linkRecord")}</h2>
        <label className="block space-y-1">
          <span className="block font-semibold">{t("recordNumber")}</span>
          <input value={number} onChange={(e) => setNumber(e.target.value)} maxLength={30} dir="ltr" className={fieldInput} placeholder="SUG-000123" />
        </label>
        <p className="text-sm text-ink-muted">{t("linkHelp")}</p>
        <button type="submit" className={smallButton} disabled={busy || !number.trim()}>{t("link")}</button>
      </form>
      <SaveStatusLine status={status} />
    </div>
  );
}

/** "Remove" next to a linked record. */
export function UnlinkButton({ itemId, ticketId, csrfToken, label }: { itemId: string; ticketId: string; csrfToken: string; label: string }) {
  const confirm = useConfirm();
  const router = useRouter();
  const { run, busy } = useSaver();
  return (
    <button type="button" className={smallButton} disabled={busy} aria-label={label} onClick={async () => { if (await confirm()) (async () => {
      if (await run(async () => { await deleteRequest(`/v1/improvement-items/${itemId}/links/${ticketId}`, csrfToken); return true; })) router.refresh();
    })(); }}>{label}</button>
  );
}

/** Settings → Improvement (task P2): customer voice themes and the register's number prefix. */
export function ImprovementSettingsForm({ themes, prefix, csrfToken }: { themes: VoiceThemeSettings; prefix: string; csrfToken: string }) {
  const t = useTranslations("improvement.settings");
  const router = useRouter();
  const id = useId();
  const { status, run, busy } = useSaver();
  const [enabled, setEnabled] = useState(themes.enabled);
  const [days, setDays] = useState(String(themes.windowDays));
  const [minimum, setMinimum] = useState(String(themes.minimumRecords));
  const [numberPrefix, setNumberPrefix] = useState(prefix);
  return (
    <form className="space-y-4" aria-labelledby={`${id}-heading`} onSubmit={async (e) => {
      e.preventDefault();
      const saved = await run(async () => {
        await putJson("/v1/settings/improvement/themes", { enabled, windowDays: Number(days), minimumRecords: Number(minimum) }, csrfToken);
        return putJson("/v1/settings/improvement", { numberPrefix: numberPrefix.trim() }, csrfToken);
      });
      if (saved) router.refresh();
    }}>
      <h2 id={`${id}-heading`} className="text-xl font-bold">{t("themesHeading")}</h2>
      {!themes.aiAvailable && (
        <p role="note" className="rounded-card border border-warn p-(--space-card) bg-surface shadow-card">
          {t.rich("aiOff", { link: (chunks) => <Link href="/settings/ai" className="font-semibold text-brand underline">{chunks}</Link> })}
        </p>
      )}
      <label className="inline-flex items-center gap-2">
        <input type="checkbox" checked={enabled} onChange={(e) => setEnabled(e.target.checked)} />
        <span className="font-semibold">{t("enabled")}</span>
      </label>
      <div className="grid gap-4 sm:grid-cols-2">
        <div className="space-y-1">
          <label className="block space-y-1">
            <span className="block font-semibold">{t("windowDays")}</span>
            <input type="number" min={30} max={180} value={days} onChange={(e) => setDays(e.target.value)} className={fieldInput} aria-describedby={`${id}-days-help`} />
          </label>
          <p id={`${id}-days-help`} className="block text-sm text-ink-muted">{t("windowDaysHelp")}</p>
        </div>
        <div className="space-y-1">
          <label className="block space-y-1">
            <span className="block font-semibold">{t("minimumRecords")}</span>
            <input type="number" min={3} max={100} value={minimum} onChange={(e) => setMinimum(e.target.value)} className={fieldInput} aria-describedby={`${id}-min-help`} />
          </label>
          <p id={`${id}-min-help`} className="block text-sm text-ink-muted">{t("minimumRecordsHelp")}</p>
        </div>
      </div>
      <h2 className="text-xl font-bold">{t("registerHeading")}</h2>
      <div className="max-w-xs space-y-1">
        <label className="block space-y-1">
          <span className="block font-semibold">{t("numberPrefix")}</span>
          <input value={numberPrefix} onChange={(e) => setNumberPrefix(e.target.value.toUpperCase())} maxLength={10} pattern="[A-Z]{2,10}" dir="ltr" className={fieldInput} aria-describedby={`${id}-prefix-help`} />
        </label>
        <p id={`${id}-prefix-help`} className="block text-sm text-ink-muted">{t("numberPrefixHelp")}</p>
      </div>
      <button type="submit" className={primaryButton} disabled={busy}>{t("save")}</button>
      <SaveStatusLine status={status} />
    </form>
  );
}
