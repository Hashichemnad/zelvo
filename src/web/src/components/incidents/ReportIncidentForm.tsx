"use client";

import { OutageNotice } from "@/components/status-page/OutageNotice";
import type { PortalOutage } from "@/lib/status-page";
import { useEffect, useId, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { useRouter } from "@/i18n/navigation";
import { ApiError, getJson, postFile, postJson } from "@/lib/client-api";
import { CameraButtons } from "@/components/pwa/CameraButtons";
import { ScreenRecorder } from "@/components/recording/ScreenRecorder";
import { withRecordingSeconds, type RecordingOptions } from "@/lib/recording";
import { offlineWorkAllowed } from "@/lib/pwa/app-state";
import { isConnectionFailure, queueWork } from "@/lib/pwa/offline-store";
import { FormRenderer } from "@/components/forms/FormRenderer";
import { checkAnswers } from "@/lib/forms/check";
import type { AnswerError, Answers, ResolvedForm } from "@/lib/forms/types";
import { selectableNodes, textOf, type GroupSummary, type TreeNode } from "@/lib/directory";
import { levelName, staffChannels, type Incident, type IncidentSettings, type Locale, type Person, type TicketChannel } from "@/lib/incidents";

export const inputClass =
  "w-full rounded-control border border-line bg-surface px-3 py-2 text-ink focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand";
export const buttonClass =
  "rounded-control bg-brand px-4 py-2 font-semibold text-on-brand focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-60";
export const secondaryButtonClass =
  "rounded-control border border-line px-3 py-1.5 text-sm font-semibold text-ink hover:bg-surface-muted focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-60";

export interface ReportIncidentFormProps {
  csrfToken: string;
  settings: IncidentSettings | null;
  /** Where the new incident opens: "/my-incidents" (requesters) or "/incidents" (staff). */
  basePath: string;
  /** Staff logging an incident for someone else: requester, channel, impact and urgency. */
  staff?: { requesters: Person[]; assignees: Person[] | null };
  /** The closed incident this one follows up. */
  followUpOf?: { id: string; number: string } | null;
  /** Active categories and locations to choose from, and groups for staff who assign (task B2). */
  directory?: { categories: TreeNode[]; locations: TreeNode[]; groups: GroupSummary[] | null } | null;
  /** Task J1: photos and files the requester adds (camera on phones), uploaded once the incident exists. */
  attachments?: { maxSizeMb: number; allowedExtensions: string[] } | null;
  /** Task N3: active outages shown before the incident is raised (requesters), narrowed by the chosen category; null while the status page is off or not licensed. */
  outages?: PortalOutage[] | null;
  /** Task S1: "Record my screen" for requesters (module 31); null while off or not licensed. */
  recording?: RecordingOptions | null;
  /** Task S1: open the recorder at once (`?record=1`, the Create menu's "Record my screen"). */
  recordOnOpen?: boolean;
}

/**
 * "Report an incident" for requesters (title and description; the portal, D2, reuses it) and
 * "Log an incident" for staff, who also choose the requester, channel, impact, urgency and assignee.
 */
export function ReportIncidentForm({ csrfToken, settings, basePath, staff, followUpOf, directory, attachments, outages, recording, recordOnOpen = false }: ReportIncidentFormProps) {
  const t = useTranslations("incidents.form");
  const tIncidents = useTranslations("incidents");
  const tCommon = useTranslations("common");
  const locale = useLocale() as Locale;
  const router = useRouter();
  const id = useId();
  const [title, setTitle] = useState("");
  const [description, setDescription] = useState("");
  const [requesterId, setRequesterId] = useState("");
  const [channel, setChannel] = useState<TicketChannel>("Phone");
  const [impact, setImpact] = useState(2);
  const [urgency, setUrgency] = useState(2);
  const [assigneeId, setAssigneeId] = useState("");
  const [categoryId, setCategoryId] = useState("");
  const [locationId, setLocationId] = useState("");
  const [groupId, setGroupId] = useState("");
  const [status, setStatus] = useState<"idle" | "saving" | "failed" | "invalid" | "rateLimited" | "notInGroup" | "formInvalid" | "formChanged" | "queued">("idle");
  // Task C1: the category's form, its answers and the problems found in them.
  const [form, setForm] = useState<ResolvedForm | null>(null);
  const [formAnswers, setFormAnswers] = useState<Answers>({});
  const [formErrors, setFormErrors] = useState<AnswerError[]>([]);
  const [formReload, setFormReload] = useState(0);
  const [files, setFiles] = useState<File[]>([]);
  // Task S1: the length of each kept screen recording among the files, uploaded as a recording.
  const [recordings, setRecordings] = useState<Map<File, number>>(() => new Map());
  const [filesProblem, setFilesProblem] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    const query = new URLSearchParams({ recordType: "Incident", language: locale });
    if (categoryId) query.set("categoryId", categoryId);
    if (staff && requesterId) query.set("requesterId", requesterId);
    getJson<ResolvedForm>(`/v1/forms/resolve?${query}`)
      .then((resolved) => {
        if (cancelled) return;
        setForm(resolved.form ? resolved : null);
        setFormErrors([]);
        // Answers to fields that are still there are kept.
        setFormAnswers((current) => Object.fromEntries(Object.entries(current).filter(([key]) => resolved.fields.some((f) => f.field.key === key))));
      })
      .catch(() => {
        if (!cancelled) setForm(null);
      });
    return () => {
      cancelled = true;
    };
  }, [categoryId, requesterId, staff, locale, formReload]);
  const categories = selectableNodes(directory?.categories ?? []);
  const locations = selectableNodes(directory?.locations ?? []);
  const groups = staff?.assignees ? (directory?.groups ?? []).filter((g) => g.active) : [];
  const matrix = settings?.priorityMatrix;

  async function submit(event: React.FormEvent) {
    event.preventDefault();
    if (title.trim().length < 3) {
      setStatus("invalid");
      return;
    }
    let formBody: { formVersionId: string; formAnswers: Answers } | null = null;
    if (form?.form) {
      const checked = checkAnswers(form.fields.map((f) => f.field), formAnswers, form.defaults);
      setFormErrors(checked.errors);
      if (checked.errors.length > 0) {
        setStatus("formInvalid");
        focusFirstError(checked.errors);
        return;
      }
      formBody = { formVersionId: form.form.versionId, formAnswers: checked.toSend };
    }
    setStatus("saving");
    const body: Record<string, unknown> = { title: title.trim(), description: description.trim() || undefined, followUpOfId: followUpOf?.id, ...formBody };
    if (categoryId) body.categoryId = categoryId;
    if (locationId) body.locationId = locationId;
    if (staff) {
      Object.assign(body, { requesterId: requesterId || undefined, channel, impact, urgency, assigneeId: assigneeId || undefined, groupId: groupId || undefined });
    }
    try {
      const created = await postJson<Incident>("/v1/incidents", body, csrfToken);
      // Task J1: the photos and files go through the incident's checked and scanned upload.
      let refused = 0;
      for (const file of files) {
        const seconds = recordings.get(file);
        const path = `/v1/incidents/${created.id}/attachments`;
        await postFile(seconds ? withRecordingSeconds(path, seconds) : path, file, csrfToken).catch(() => {
          refused++;
        });
      }
      router.push(refused > 0 ? `${basePath}/${created.id}?filesRefused=${refused}` : `${basePath}/${created.id}`);
    } catch (error) {
      // Task J1: a requester's new incident without a connection waits on the device and is sent when it is back.
      if (!staff && files.length === 0 && isConnectionFailure(error) && offlineWorkAllowed()) {
        try {
          await queueWork({ kind: "incident", path: "/v1/incidents", body, summary: title.trim() });
          setTitle("");
          setDescription("");
          setFormAnswers({});
          setStatus("queued");
        } catch {
          setStatus("failed");
        }
        return;
      }
      const errors = error instanceof ApiError ? (error.details.errors as Record<string, unknown> | undefined) : undefined;
      const answerErrors = error instanceof ApiError ? (error.details.formErrors as AnswerError[] | undefined) : undefined;
      if (answerErrors?.length) {
        setFormErrors(answerErrors);
        setStatus("formInvalid");
        focusFirstError(answerErrors);
        return;
      }
      if (error instanceof ApiError && error.code === "form-changed") {
        setStatus("formChanged");
        setFormReload((n) => n + 1);
        return;
      }
      setStatus(
        error instanceof ApiError && error.rateLimited
          ? "rateLimited"
          : errors && "assigneeId" in errors
            ? "notInGroup"
            : error instanceof ApiError && error.status === 400
              ? "invalid"
              : "failed",
      );
    }
  }

  function addFiles(added: File[]) {
    if (!attachments) return;
    setFilesProblem(null);
    const ok: File[] = [];
    for (const file of added) {
      const extension = file.name.includes(".") ? file.name.split(".").pop()!.toLowerCase() : "";
      if (!attachments.allowedExtensions.includes(extension)) setFilesProblem(t("fileTypeRefused", { name: file.name }));
      else if (file.size > attachments.maxSizeMb * 1024 * 1024) setFilesProblem(t("fileTooLarge", { name: file.name, size: attachments.maxSizeMb }));
      else ok.push(file);
    }
    setFiles((current) => [...current, ...ok].slice(0, 10));
  }

  function focusFirstError(errors: AnswerError[]) {
    const key = errors[0]?.field.split(".")[0];
    if (!key) return;
    requestAnimationFrame(() => {
      const target = document.querySelector<HTMLElement>(`[data-field="${CSS.escape(key)}"] input, [data-field="${CSS.escape(key)}"] select, [data-field="${CSS.escape(key)}"] textarea, [data-field="${CSS.escape(key)}"] button`);
      target?.focus();
    });
  }

  const levelSelect = (name: "impact" | "urgency", value: number, set: (v: number) => void) => (
    <div className="space-y-1">
      <label htmlFor={`${id}-${name}`} className="block font-semibold">
        {t(name)}
      </label>
      <select id={`${id}-${name}`} value={value} onChange={(e) => set(Number(e.target.value))} className={inputClass}>
        {(name === "impact" ? matrix?.impacts : matrix?.urgencies)?.map((level) => (
          <option key={level.level} value={level.level}>
            {levelName(name === "impact" ? matrix!.impacts : matrix!.urgencies, level.level, locale)}
          </option>
        ))}
      </select>
    </div>
  );

  return (
    <form onSubmit={submit} className="max-w-2xl space-y-5" data-testid="report-incident" noValidate>
      {followUpOf && <p className="font-semibold">{t("followUpOf", { number: followUpOf.number })}</p>}
      {!staff && outages && <OutageNotice outages={outages} csrfToken={csrfToken} categoryId={categoryId} />}
      <div className="space-y-1">
        <label htmlFor={`${id}-title`} className="block font-semibold">
          {t("title")}
        </label>
        <input
          id={`${id}-title`}
          name="title"
          value={title}
          onChange={(e) => {
            setTitle(e.target.value);
            setStatus("idle");
          }}
          required
          minLength={3}
          maxLength={300}
          dir="auto"
          aria-describedby={`${id}-title-hint`}
          aria-invalid={status === "invalid" ? true : undefined}
          className={inputClass}
        />
        <p id={`${id}-title-hint`} className="text-sm text-ink-muted">
          {t("titleHint")}
        </p>
      </div>
      <div className="space-y-1">
        <label htmlFor={`${id}-description`} className="block font-semibold">
          {t("description")}
        </label>
        <textarea
          id={`${id}-description`}
          name="description"
          value={description}
          onChange={(e) => setDescription(e.target.value)}
          rows={6}
          maxLength={20000}
          dir="auto"
          aria-describedby={`${id}-description-hint`}
          className={inputClass}
        />
        <p id={`${id}-description-hint`} className="text-sm text-ink-muted">
          {t("descriptionHint")}
        </p>
      </div>
      {(categories.length > 0 || locations.length > 0) && (
        <div className="grid gap-4 sm:grid-cols-2">
          {categories.length > 0 && (
            <div className="space-y-1">
              <label htmlFor={`${id}-category`} className="block font-semibold">
                {t("category")}
              </label>
              <select id={`${id}-category`} value={categoryId} onChange={(e) => setCategoryId(e.target.value)} className={inputClass}>
                <option value="">{t("notSure")}</option>
                {categories.map((node) => (
                  <option key={node.id} value={node.id}>
                    {textOf(node.path, locale) || textOf(node.name, locale)}
                  </option>
                ))}
              </select>
            </div>
          )}
          {locations.length > 0 && (
            <div className="space-y-1">
              <label htmlFor={`${id}-location`} className="block font-semibold">
                {t("location")}
              </label>
              <select id={`${id}-location`} value={locationId} onChange={(e) => setLocationId(e.target.value)} className={inputClass}>
                <option value="">{t("notSure")}</option>
                {locations.map((node) => (
                  <option key={node.id} value={node.id}>
                    {textOf(node.path, locale) || textOf(node.name, locale)}
                  </option>
                ))}
              </select>
            </div>
          )}
        </div>
      )}
      {form?.form && (
        <section aria-labelledby={`${id}-form`} className="space-y-3 rounded-card border border-line p-(--space-card)">
          <h2 id={`${id}-form`} className="text-lg font-semibold">{textOf(form.form.name, locale)}</h2>
          {textOf(form.form.description, locale) && <p className="text-ink-muted">{textOf(form.form.description, locale)}</p>}
          <FormRenderer fields={form.fields} answers={formAnswers} onChange={(answers) => { setFormAnswers(answers); if (status === "formInvalid") setStatus("idle"); }}
            defaults={form.defaults} references={form.references} errors={formErrors} contentLocale={locale}
            locations={directory?.locations ?? []} csrfToken={csrfToken} idPrefix={`${id}-answers`} />
        </section>
      )}
      {attachments && !staff && (
        <fieldset className="min-w-0 space-y-2" data-testid="report-files">
          <legend className="font-semibold">{t("files")}</legend>
          <input id={`${id}-files`} type="file" multiple aria-label={t("files")} aria-describedby={`${id}-files-hint`}
            accept={attachments.allowedExtensions.map((e) => `.${e}`).join(",")} className="block w-full max-w-full text-sm"
            onChange={(e) => {
              addFiles(Array.from(e.target.files ?? []));
              e.target.value = "";
            }} />
          <CameraButtons allowed={attachments.allowedExtensions} onFile={(file) => addFiles([file])} />
          <ScreenRecorder options={recording ?? null} autoOpen={recordOnOpen} allowed={attachments.allowedExtensions}
            onFile={(file) => addFiles([file])}
            onKeep={async (file, seconds) => {
              setRecordings((current) => new Map(current).set(file, seconds));
              setFiles((current) => [...current, file]);
            }} />
          <p id={`${id}-files-hint`} className="text-sm text-ink-muted">
            {t("filesHint", { size: attachments.maxSizeMb, types: attachments.allowedExtensions.join(", ") })}
          </p>
          {files.length > 0 && (
            <ul className="space-y-1">
              {files.map((file, index) => (
                <li key={`${file.name}-${index}`} className="flex flex-wrap items-center gap-2 text-sm">
                  <span dir="auto" className="break-all">{file.name}</span>
                  <button type="button" className="font-semibold text-brand underline" onClick={() => setFiles((current) => current.filter((_, i) => i !== index))}>
                    {t("removeFile", { name: file.name })}
                  </button>
                </li>
              ))}
            </ul>
          )}
          {filesProblem && <p role="alert" className="text-sm text-bad">{filesProblem}</p>}
        </fieldset>
      )}
      {staff && (
        <fieldset className="grid gap-4 sm:grid-cols-2">
          <div className="space-y-1">
            <label htmlFor={`${id}-requester`} className="block font-semibold">
              {t("requester")}
            </label>
            <select id={`${id}-requester`} value={requesterId} onChange={(e) => setRequesterId(e.target.value)} className={inputClass}>
              <option value="">{t("requesterSelf")}</option>
              {staff.requesters.map((person) => (
                <option key={person.id} value={person.id}>
                  {person.displayName ?? person.id}
                </option>
              ))}
            </select>
          </div>
          <div className="space-y-1">
            <label htmlFor={`${id}-channel`} className="block font-semibold">
              {t("channel")}
            </label>
            <select id={`${id}-channel`} value={channel} onChange={(e) => setChannel(e.target.value as TicketChannel)} className={inputClass}>
              {staffChannels.map((c) => (
                <option key={c} value={c}>
                  {tIncidents(`channels.${c}`)}
                </option>
              ))}
            </select>
          </div>
          {levelSelect("impact", impact, setImpact)}
          {levelSelect("urgency", urgency, setUrgency)}
          {matrix && (
            <p className="sm:col-span-2" aria-live="polite">
              {t("priorityPreview", { priority: levelName(matrix.priorities, matrix.matrix[impact - 1]?.[urgency - 1], locale) })}
            </p>
          )}
          {staff.assignees && groups.length > 0 && (
            <div className="space-y-1">
              <label htmlFor={`${id}-group`} className="block font-semibold">
                {t("group")}
              </label>
              <select id={`${id}-group`} value={groupId} onChange={(e) => setGroupId(e.target.value)} aria-describedby={`${id}-group-hint`} className={inputClass}>
                <option value="">{t("byRules")}</option>
                {groups.map((g) => (
                  <option key={g.id} value={g.id}>
                    {textOf(g.name, locale)}
                  </option>
                ))}
              </select>
              <p id={`${id}-group-hint`} className="text-sm text-ink-muted">
                {t("groupHint")}
              </p>
            </div>
          )}
          {staff.assignees && (
            <div className="space-y-1">
              <label htmlFor={`${id}-assignee`} className="block font-semibold">
                {t("assignee")}
              </label>
              <select id={`${id}-assignee`} value={assigneeId} onChange={(e) => setAssigneeId(e.target.value)} className={inputClass}>
                <option value="">{t("nobody")}</option>
                {staff.assignees.map((person) => (
                  <option key={person.id} value={person.id}>
                    {person.displayName ?? person.id}
                  </option>
                ))}
              </select>
            </div>
          )}
        </fieldset>
      )}
      <div className="flex flex-wrap items-center gap-4">
        <button type="submit" disabled={status === "saving"} className={buttonClass}>
          {status === "saving" ? t("submitting") : staff ? t("submitStaff") : t("submit")}
        </button>
        <p role="status" aria-live="polite" className={status === "queued" ? "" : "text-bad"}>
          {status === "invalid" ? t("titleRequired") : status === "formInvalid" ? t("formInvalid") : status === "formChanged" ? t("formChanged") : status === "notInGroup" ? t("notInGroup") : status === "failed" ? t("failed") : status === "queued" ? t("queued") : status === "rateLimited" ? tCommon("rateLimited") : ""}
        </p>
      </div>
    </form>
  );
}
