"use client";

import { ArrowDown, ArrowUp, Plus, Trash2 } from "lucide-react";
import { useId, useState, type FormEvent } from "react";
import { useLocale, useTranslations } from "next-intl";
import { BilingualInputs } from "@/components/directory/common";
import { Button, IconButton } from "@/components/ui/Button";
import { controlClass } from "@/components/ui/Button.classes";
import { ProblemsSummary, problemsFrom, type Problem } from "@/components/ui/ProblemsSummary";
import { SaveBar } from "@/components/ui/SaveBar";
import { putJson } from "@/lib/client-api";
import { nameIn } from "@/lib/reports";
import { maxEditDays, maxWorkTypes, workTypeKey, type TimeSettings, type WorkType } from "@/lib/time";

/** A kind being edited; `isNew` until it is saved, when its key is made from its name. */
interface Kind extends WorkType {
  isNew?: boolean;
}

/**
 * Settings → Time tracking (task T3). Kinds of work that were saved are turned off rather than
 * removed, because time already logged names them.
 */
export function TimeSettingsForm({ initial, csrfToken }: { initial: TimeSettings; csrfToken: string }) {
  const t = useTranslations("settings.time");
  const locale = useLocale();
  const id = useId();
  const [saved, setSaved] = useState(initial);
  const [days, setDays] = useState(String(initial.editDays));
  const [kinds, setKinds] = useState<Kind[]>(initial.workTypes);
  const [added, setAdded] = useState(0);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ ok: boolean; text: string } | null>(null);
  const [problems, setProblems] = useState<Problem[]>([]);
  const dirty = days !== String(saved.editDays) || JSON.stringify(kinds) !== JSON.stringify(saved.workTypes);
  const change = (key: string, values: Partial<Kind>) => setKinds((list) => list.map((k) => (k.key === key ? { ...k, ...values } : k)));
  const move = (index: number, by: number) => setKinds((list) => {
    const next = [...list];
    const [kind] = next.splice(index, 1);
    next.splice(index + by, 0, kind!);
    return next;
  });

  async function submit(event: FormEvent) {
    event.preventDefault();
    setProblems([]);
    const editDays = days.trim() === "" ? NaN : Number(days);
    const failed = !Number.isInteger(editDays) || editDays < 0 || editDays > maxEditDays ? t("daysInvalid", { max: maxEditDays })
      : kinds.some((k) => !k.name.en?.trim() || !k.name.ar?.trim()) ? t("namesRequired")
        : !kinds.some((k) => k.active) ? t("oneActive") : null;
    if (failed) {
      setMessage({ ok: false, text: failed });
      return;
    }
    const used = kinds.filter((k) => !k.isNew).map((k) => k.key);
    const workTypes = kinds.map(({ isNew, ...kind }): WorkType => {
      const key = isNew ? workTypeKey(kind.name.en ?? "", used) : kind.key;
      if (isNew) used.push(key);
      return { ...kind, key, name: { en: kind.name.en!.trim(), ar: kind.name.ar!.trim() } };
    });
    setBusy(true);
    try {
      const next = await putJson<TimeSettings>("/v1/settings/time", { editDays, workTypes }, csrfToken);
      setSaved(next);
      setDays(String(next.editDays));
      setKinds(next.workTypes);
      setMessage({ ok: true, text: t("saved") });
    } catch (error) {
      setProblems(problemsFrom(error));
      setMessage({ ok: false, text: t("failed") });
    } finally {
      setBusy(false);
    }
  }

  return (
    <form onSubmit={submit} className="max-w-3xl space-y-(--space-gap)" noValidate data-testid="time-settings">
      {problems.length > 0 && <ProblemsSummary problems={problems} />}
      <div className="space-y-1">
        <label htmlFor={`${id}-days`} className="block font-semibold">{t("editDays")}</label>
        <input id={`${id}-days`} type="number" inputMode="numeric" min={0} max={maxEditDays} value={days} aria-describedby={`${id}-days-help`} className={`${controlClass} max-w-32`}
          onChange={(e) => setDays(e.target.value)} />
        <p id={`${id}-days-help`} className="text-sm text-ink-muted">{t("editDaysHelp")}</p>
      </div>
      <section aria-labelledby={`${id}-kinds`} className="space-y-3">
        <h2 id={`${id}-kinds`} className="text-lg font-semibold">{t("workTypes")}</h2>
        <p className="text-sm text-ink-muted">{t("workTypesHelp")}</p>
        <ol className="space-y-3">
          {kinds.map((kind, index) => {
            const name = nameIn(kind.name, locale) || t("newKind");
            return (
              <li key={kind.key} className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) shadow-card" data-testid="work-type">
                <BilingualInputs id={`${id}-${kind.key}`} label={t("name", { number: index + 1 })} en={kind.name.en ?? ""} ar={kind.name.ar ?? ""}
                  onChange={(value) => change(kind.key, { name: value })} />
                <div className="flex flex-wrap items-center gap-x-5 gap-y-2">
                  <label className="flex min-h-[24px] items-center gap-2">
                    <input type="checkbox" className="size-[20px]" checked={kind.billable} onChange={(e) => change(kind.key, { billable: e.target.checked })} />{t("billable")}
                  </label>
                  <label className="flex min-h-[24px] items-center gap-2">
                    <input type="checkbox" className="size-[20px]" checked={kind.active} onChange={(e) => change(kind.key, { active: e.target.checked })} />{t("active")}
                  </label>
                  <span className="ms-auto flex gap-1">
                    <IconButton label={t("moveUp", { name })} icon={<ArrowUp aria-hidden="true" className="size-4" />} disabled={index === 0} onClick={() => move(index, -1)} />
                    <IconButton label={t("moveDown", { name })} icon={<ArrowDown aria-hidden="true" className="size-4" />} disabled={index === kinds.length - 1} onClick={() => move(index, 1)} />
                    {kind.isNew && <IconButton label={t("remove", { name })} icon={<Trash2 aria-hidden="true" className="size-4" />} onClick={() => setKinds((list) => list.filter((k) => k.key !== kind.key))} />}
                  </span>
                </div>
              </li>
            );
          })}
        </ol>
        {kinds.length < maxWorkTypes && (
          <Button variant="secondary" icon={<Plus aria-hidden="true" className="size-4" />} onClick={() => {
            // A key of its own while it is edited; ":" never appears in a saved one.
            setKinds((list) => [...list, { key: `new:${added}`, name: { en: "", ar: "" }, billable: true, active: true, isNew: true }]);
            setAdded(added + 1);
          }}>{t("add")}</Button>
        )}
      </section>
      <SaveBar dirty={dirty} busy={busy} status={message?.text ?? null} statusTone={message?.ok ? "ok" : "bad"}
        onDiscard={() => { setDays(String(saved.editDays)); setKinds(saved.workTypes); setMessage(null); setProblems([]); }} />
    </form>
  );
}
