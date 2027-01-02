"use client";

import { Pencil, Trash2 } from "lucide-react";
import { useState } from "react";
import { useTranslations } from "next-intl";
import { Link, useRouter } from "@/i18n/navigation";
import { ApiError, deleteRequest, patchJson } from "@/lib/client-api";
import { textOf } from "@/lib/directory";
import { formatDay, nameIn } from "@/lib/reports";
import { formatDuration, ticketHref, type TimeDisplay, type TimeEntry, type TimeTask, type WorkType } from "@/lib/time";
import { Badge } from "@/components/ui/Badge";
import { IconButton } from "@/components/ui/Button";
import { DataTable, type Column } from "@/components/ui/DataTable";
import { Dialog } from "@/components/ui/Dialog";
import { EmptyState } from "@/components/ui/EmptyState";
import { useConfirm } from "@/components/ui/useConfirm";
import { TimeForm } from "./TimeForm";

/** Time entries as a table (task T3), with Change and Delete on those the person may change. */
export function TimeList({ entries, tasks, workTypes, today, display, csrfToken, withTicket = false, caption }: {
  entries: TimeEntry[];
  /** The ticket's tasks; the Time page shows entries of many tickets and passes none. */
  tasks: TimeTask[];
  workTypes: WorkType[];
  today: string;
  display: TimeDisplay;
  csrfToken: string;
  withTicket?: boolean;
  caption: string;
}) {
  const t = useTranslations("time");
  const router = useRouter();
  const confirm = useConfirm();
  const [editing, setEditing] = useState<TimeEntry | null>(null);
  const [message, setMessage] = useState<{ ok: boolean; text: string } | null>(null);
  const day = (value: string) => formatDay(value, display);
  const length = (entry: TimeEntry) => formatDuration(entry.minutes, t, display.locale, display.digits);

  async function remove(entry: TimeEntry) {
    if (!(await confirm({ title: t("deleteTitle"), description: t("deleteHelp", { person: entry.person.name, duration: length(entry), date: day(entry.date) }), confirmLabel: t("actions.delete") }))) return;
    try {
      await deleteRequest(`/v1/time-entries/${entry.id}`, csrfToken);
      setMessage({ ok: true, text: t("deleted") });
      router.refresh();
    } catch (error) {
      const code = error instanceof ApiError ? error.code : null;
      setMessage({ ok: false, text: code && t.has(`errors.${code}` as never) ? t(`errors.${code}` as never) : t("errors.failed") });
    }
  }

  const columns: Column<TimeEntry>[] = [
    { key: "date", header: t("fields.date"), cell: (e) => <span className="whitespace-nowrap">{day(e.date)}</span> },
    ...(withTicket ? [{
      key: "ticket", header: t("fields.ticket"), label: t("fields.ticket"),
      cell: (e: TimeEntry) => e.ticket.title === null ? <span dir="ltr">{e.ticket.number}</span> : (
        <>
          <Link href={ticketHref(e.ticket)} className="inline-block min-h-[24px] whitespace-nowrap font-semibold text-brand underline-offset-4 hover:underline"><span dir="ltr">{e.ticket.number}</span></Link>
          {" "}<span dir="auto">{e.ticket.title}</span>
        </>
      ),
    } satisfies Column<TimeEntry>] : []),
    { key: "person", header: t("fields.person"), label: t("fields.person"), cell: (e) => <bdi>{e.person.name}</bdi> },
    { key: "duration", header: t("fields.time"), label: t("fields.time"), align: "end", cell: (e) => <span className="whitespace-nowrap tabular-nums">{length(e)}</span> },
    { key: "workType", header: t("fields.workType"), label: t("fields.workType"), cell: (e) => <bdi>{nameIn(e.workTypeName, display.locale) || e.workType}</bdi> },
    { key: "billable", header: t("fields.billable"), label: t("fields.billable"), cell: (e) => <span className="whitespace-nowrap"><Badge tone={e.billable ? "ok" : "neutral"}>{t(e.billable ? "billable" : "notBillable")}</Badge></span> },
    {
      key: "note", header: t("fields.note"), label: t("fields.note"),
      cell: (e) => (
        <>
          {e.task && <span className="block font-semibold" dir="auto">{textOf(e.task.name, display.locale as "en" | "ar")}</span>}
          {e.note ? <span className="whitespace-pre-wrap" dir="auto">{e.note}</span> : !e.task && "—"}
        </>
      ),
    },
    {
      key: "actions", header: <span className="sr-only">{t("actions.label")}</span>, align: "end",
      cell: (e) => e.canEdit && (
        <span className="inline-flex gap-1">
          <IconButton label={t("actions.edit", { date: day(e.date), person: e.person.name })} icon={<Pencil aria-hidden="true" className="size-4" />} onClick={() => setEditing(e)} />
          <IconButton label={t("actions.deleteEntry", { date: day(e.date), person: e.person.name })} icon={<Trash2 aria-hidden="true" className="size-4" />} onClick={() => void remove(e)} />
        </span>
      ),
    },
  ];

  return (
    <div className="space-y-2" data-testid="time-list">
      <DataTable caption={caption} captionHidden columns={columns} rows={entries} rowKey={(e) => e.id} rowTestId={() => "time-entry"}
        empty={<EmptyState title={t(withTicket ? "emptyPage" : "empty")} />} />
      <p role="status" aria-live="polite" className={message?.ok ? "text-ok" : "text-bad"}>{message?.text}</p>
      {editing && (
        <Dialog open onOpenChange={(open) => { if (!open) setEditing(null); }} title={t("form.edit")} description={editing.person.name}>
          <TimeForm kind="edit" workTypes={workTypes} tasks={withTicket ? [] : tasks} today={today} entry={editing} onCancel={() => setEditing(null)}
            onSave={async (values) => {
              await patchJson(`/v1/time-entries/${editing.id}`, values, csrfToken, { "If-Match": editing.etag });
              setEditing(null);
              setMessage({ ok: true, text: t("saved") });
              router.refresh();
            }} />
        </Dialog>
      )}
    </div>
  );
}
