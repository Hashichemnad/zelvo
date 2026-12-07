"use client";

import { useId, useState, type FormEvent } from "react";
import { useLocale, useTranslations } from "next-intl";
import { BilingualInputs, Localized, SaveStatusLine, useSaver } from "@/components/directory/common";
import { cellClass, inputClass, primaryButton, secondaryButton, tableClass } from "@/components/settings/integrations/ui";
import { Link, useRouter } from "@/i18n/navigation";
import { postJson, putJson } from "@/lib/client-api";
import { formatDateTime, type DateDisplayOptions } from "@/lib/format";
import { scriptKeyPattern, starterCode, type Script, type ScriptOptions, type ScriptSettings, type ScriptSummary } from "@/lib/scripts";

/**
 * Settings → Scripts (task X1, module 28): the tenant's scripts with their approved version and
 * draft, a form to start one, and the settings (self-approval, runs a minute).
 */
export function ScriptsPanel({
  scripts,
  options,
  settings,
  canApprove,
  csrfToken,
  display,
}: {
  scripts: ScriptSummary[];
  options: ScriptOptions;
  settings: ScriptSettings;
  canApprove: boolean;
  csrfToken: string;
  display: DateDisplayOptions;
}) {
  const t = useTranslations("scripts");
  const locale = useLocale() as "en" | "ar";
  const router = useRouter();
  const id = useId();
  const saver = useSaver();
  const settingsSaver = useSaver();
  const [key, setKey] = useState("");
  const [name, setName] = useState({ en: "", ar: "" });
  const [roleId, setRoleId] = useState(options.roles.find((r) => r.key === "agent")?.id ?? options.roles[0]?.id ?? "");
  const [problem, setProblem] = useState<string | null>(null);
  const [selfApproval, setSelfApproval] = useState(settings.selfApproval);
  const [runsPerMinute, setRunsPerMinute] = useState(String(settings.runsPerMinute));
  const date = (value: string | null) => (value ? formatDateTime(new Date(value), display) : t("never"));

  async function create(event: FormEvent) {
    event.preventDefault();
    if (!scriptKeyPattern.test(key)) return setProblem("key");
    if (!name.en.trim() && !name.ar.trim()) return setProblem("name");
    if (!roleId) return setProblem("role");
    setProblem(null);
    const created = await saver.run(() =>
      postJson<Script>("/v1/scripts", {
        key,
        name: { en: name.en.trim() || null, ar: name.ar.trim() || null },
        draft: { code: starterCode, roleId, scopes: [], inputs: [], outputs: [], hosts: [], timeoutSeconds: 5 },
      }, csrfToken),
    );
    if (created) router.push(`/settings/scripts/${created.id}`);
  }

  async function saveSettings(event: FormEvent) {
    event.preventDefault();
    const n = Number(runsPerMinute);
    if (!Number.isInteger(n) || n < 1 || n > 600) return;
    await settingsSaver.run(() => putJson<ScriptSettings>("/v1/settings/scripts", { selfApproval, runsPerMinute: n }, csrfToken));
  }

  return (
    <div className="space-y-8">
      <section aria-labelledby={`${id}-list`} className="space-y-3">
        <h3 id={`${id}-list`} className="text-xl font-semibold">{t("listTitle")}</h3>
        {scripts.length === 0 ? (
          <p>{t("none")}</p>
        ) : (
          <div className="overflow-x-auto rounded-card border border-line bg-surface shadow-card">
            <table className={tableClass}>
              <caption className="sr-only">{t("listTitle")}</caption>
              <thead>
                <tr>
                  <th scope="col" className={cellClass}>{t("name")}</th>
                  <th scope="col" className={cellClass}>{t("state")}</th>
                  <th scope="col" className={cellClass}>{t("schedule")}</th>
                  <th scope="col" className={cellClass}>{t("lastRun")}</th>
                </tr>
              </thead>
              <tbody>
                {scripts.map((s) => (
                  <tr key={s.id}>
                    <td className={cellClass}>
                      <Link href={`/settings/scripts/${s.id}`} className="font-semibold underline">
                        <Localized text={s.name} locale={locale} />
                      </Link>
                      <div className="text-sm text-ink-muted" dir="ltr" lang="en">{s.key}</div>
                    </td>
                    <td className={cellClass}>
                      {!s.active ? t("inactive") : s.approvedVersion ? t("approvedVersion", { number: s.approvedVersion }) : t("notApproved")}
                      {s.draftVersion ? <div className="text-sm">{t("draftVersion", { number: s.draftVersion })}</div> : null}
                    </td>
                    <td className={cellClass}>{t(`scheduleKinds.${s.scheduleKind}`)}{s.nextRunAt ? <div className="text-sm">{t("nextRun", { at: date(s.nextRunAt) })}</div> : null}</td>
                    <td className={cellClass}>{date(s.lastRunAt)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <section aria-labelledby={`${id}-new`} className="max-w-2xl space-y-3 rounded-card border border-line p-(--space-card) bg-surface shadow-card">
        <h3 id={`${id}-new`} className="text-xl font-semibold">{t("newTitle")}</h3>
        <p className="text-sm">{t("newIntro")}</p>
        <form onSubmit={create} className="space-y-3" noValidate>
          <div className="space-y-1">
            <label htmlFor={`${id}-key`} className="block font-semibold">{t("key")}</label>
            <input id={`${id}-key`} value={key} dir="ltr" lang="en" onChange={(e) => setKey(e.target.value.trim())} className={inputClass}
              aria-describedby={`${id}-key-help`} aria-invalid={problem === "key"} maxLength={40} />
            <p id={`${id}-key-help`} className="text-sm">{t("keyHelp")}</p>
          </div>
          <BilingualInputs id={`${id}-name`} label={t("name")} en={name.en} ar={name.ar} onChange={setName} />
          <div className="space-y-1">
            <label htmlFor={`${id}-role`} className="block font-semibold">{t("role")}</label>
            <select id={`${id}-role`} value={roleId} onChange={(e) => setRoleId(e.target.value)} className={inputClass} aria-describedby={`${id}-role-help`}>
              {options.roles.filter((r) => r.key !== "tenant-admin").map((r) => (
                <option key={r.id} value={r.id}>{r.name[locale] ?? r.name.en ?? r.key}</option>
              ))}
            </select>
            <p id={`${id}-role-help`} className="text-sm">{t("roleHelp")}</p>
          </div>
          {problem ? <p role="alert" className="text-bad">{t(`problems.${problem}`)}</p> : null}
          <button type="submit" className={primaryButton} disabled={saver.busy}>{t("create")}</button>
          <SaveStatusLine status={saver.status} />
        </form>
      </section>

      <section aria-labelledby={`${id}-settings`} className="max-w-2xl space-y-3 rounded-card border border-line p-(--space-card) bg-surface shadow-card">
        <h3 id={`${id}-settings`} className="text-xl font-semibold">{t("settingsTitle")}</h3>
        <form onSubmit={saveSettings} className="space-y-3">
          <div className="flex items-start gap-2">
            <input id={`${id}-self`} type="checkbox" checked={selfApproval} disabled={!canApprove} onChange={(e) => setSelfApproval(e.target.checked)} className="mt-1" aria-describedby={`${id}-self-help`} />
            <div>
              <label htmlFor={`${id}-self`} className="font-semibold">{t("selfApproval")}</label>
              <p id={`${id}-self-help`} className="text-sm">{t("selfApprovalHelp")}</p>
            </div>
          </div>
          <div className="space-y-1">
            <label htmlFor={`${id}-rpm`} className="block font-semibold">{t("runsPerMinute")}</label>
            <input id={`${id}-rpm`} type="number" inputMode="numeric" min={1} max={600} value={runsPerMinute} disabled={!canApprove}
              onChange={(e) => setRunsPerMinute(e.target.value)} className={`${inputClass} max-w-40`} />
          </div>
          {canApprove ? (
            <>
              <button type="submit" className={secondaryButton} disabled={settingsSaver.busy}>{t("saveSettings")}</button>
              <SaveStatusLine status={settingsSaver.status} />
            </>
          ) : (
            <p className="text-sm">{t("settingsNeedApprove")}</p>
          )}
        </form>
      </section>
    </div>
  );
}
