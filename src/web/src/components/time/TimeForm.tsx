"use client";

import { useState, type FormEvent } from "react";
import { useLocale, useTranslations } from "next-intl";
import { ApiError } from "@/lib/client-api";
import { textOf } from "@/lib/directory";
import { nameIn } from "@/lib/reports";
import { readDuration, splitMinutes, type TimeEntry, type TimeTask, type WorkType } from "@/lib/time";
import { Button } from "@/components/ui/Button";
import { controlClass } from "@/components/ui/Button.classes";
import { Field } from "@/components/ui/Field";
import { ProblemsSummary, problemsFrom, type Problem } from "@/components/ui/ProblemsSummary";

const field = `block w-full ${controlClass}`;

export interface TimeValues {
  date?: string;
  minutes?: number;
  workType: string;
  billable: boolean;
  note: string;
  taskId?: string;
}

/**
 * Time to log or change (task T3): the day, how long, the kind of work, whether it is billable
 * and a note for staff. `kind` "stop" logs a timer: its length may be shortened, the day is the
 * one it was started.
 */
export function TimeForm({ kind, workTypes, tasks, today, entry, ranMinutes, onSave, onCancel }: {
  kind: "add" | "edit" | "stop";
  workTypes: WorkType[];
  tasks: TimeTask[];
  /** The organisation's day. */
  today: string;
  entry?: TimeEntry;
  /** How long the timer ran, rounded up. */
  ranMinutes?: number;
  /** Rejects with the API's refusal. */
  onSave: (values: TimeValues) => Promise<void>;
  onCancel?: () => void;
}) {
  const t = useTranslations("time");
  const locale = useLocale() as "en" | "ar";
  // An inactive kind stays on the entries that have it.
  const kinds = workTypes.filter((w) => w.active || w.key === entry?.workType);
  const start = entry ? splitMinutes(entry.minutes) : ranMinutes !== undefined ? splitMinutes(ranMinutes) : null;
  const [date, setDate] = useState(entry?.date ?? today);
  const [hours, setHours] = useState(start ? String(start.hours) : "");
  const [minutes, setMinutes] = useState(start ? String(start.minutes) : "");
  const [workType, setWorkType] = useState(entry?.workType ?? kinds[0]?.key ?? "");
  const [billable, setBillable] = useState(entry?.billable ?? kinds[0]?.billable ?? true);
  const [taskId, setTaskId] = useState(entry?.task?.id ?? "");
  const [note, setNote] = useState(entry?.note ?? "");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [problems, setProblems] = useState<Problem[]>([]);

  async function submit(event: FormEvent) {
    event.preventDefault();
    const length = readDuration(hours, minutes);
    if (length === null || (ranMinutes !== undefined && length > ranMinutes)) {
      setError(ranMinutes !== undefined ? t("errors.longerThanTimer") : t("errors.duration"));
      return;
    }
    setBusy(true);
    setError(null);
    setProblems([]);
    try {
      await onSave({
        ...(kind === "stop" ? {} : { date }), minutes: length, workType, billable, note: note.trim(), ...(taskId ? { taskId } : {}),
      });
      if (kind === "add") {
        setHours("");
        setMinutes("");
        setNote("");
      }
    } catch (problem) {
      const code = problem instanceof ApiError ? problem.code : null;
      setProblems(problemsFrom(problem) ?? []);
      setError(code && t.has(`errors.${code}` as never) ? t(`errors.${code}` as never) : t("errors.failed"));
    } finally {
      setBusy(false);
    }
  }

  return (
    <form onSubmit={submit} className="space-y-4" noValidate aria-label={t(`form.${kind}`)} data-testid={`time-form-${kind}`}>
      {problems.length > 0 && <ProblemsSummary problems={problems} />}
      <div className="grid gap-4 sm:grid-cols-2">
        {kind !== "stop" && (
          <Field label={t("fields.date")}>{(c) => <input {...c} type="date" required max={today} className={field} value={date} onChange={(e) => setDate(e.target.value)} />}</Field>
        )}
        <div className="grid grid-cols-2 gap-2">
          <Field label={t("fields.hours")}>{(c) => <input {...c} type="number" inputMode="numeric" min={0} max={24} className={field} value={hours} onChange={(e) => setHours(e.target.value)} />}</Field>
          <Field label={t("fields.minutes")}>{(c) => <input {...c} type="number" inputMode="numeric" min={0} max={59} className={field} value={minutes} onChange={(e) => setMinutes(e.target.value)} />}</Field>
        </div>
        <Field label={t("fields.workType")}>{(c) => (
          <select {...c} className={field} value={workType} onChange={(e) => {
            setWorkType(e.target.value);
            // A new choice brings its own default; the person can still change it.
            setBillable(workTypes.find((w) => w.key === e.target.value)?.billable ?? true);
          }}>
            {kinds.map((w) => <option key={w.key} value={w.key}>{nameIn(w.name, locale)}</option>)}
          </select>
        )}</Field>
        {kind !== "stop" && tasks.length > 0 && (
          <Field label={t("fields.task")}>{(c) => (
            <select {...c} className={field} value={taskId} onChange={(e) => setTaskId(e.target.value)}>
              {!entry?.task && <option value="">{t("fields.wholeTicket")}</option>}
              {tasks.map((task) => <option key={task.id} value={task.id}>{textOf(task.name, locale)}</option>)}
            </select>
          )}</Field>
        )}
      </div>
      <Field label={t("fields.note")} hint={t("fields.noteHint")}>{(c) => (
        <textarea {...c} rows={2} maxLength={1000} dir="auto" className={field} value={note} onChange={(e) => setNote(e.target.value)} />
      )}</Field>
      <label className="flex min-h-[24px] items-center gap-2">
        <input type="checkbox" className="size-[20px]" checked={billable} onChange={(e) => setBillable(e.target.checked)} />
        <span className="font-semibold">{t("fields.billable")}</span>
      </label>
      <p role="alert" className="text-bad">{error}</p>
      <div className="flex flex-wrap gap-2">
        <Button type="submit" disabled={busy}>{t(kind === "edit" ? "actions.save" : "actions.log")}</Button>
        {onCancel && <Button variant="secondary" onClick={onCancel}>{t("actions.cancel")}</Button>}
      </div>
    </form>
  );
}
