import { loadRecordTime } from "@/components/time/RecordTime";
import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { Localized } from "@/components/directory/common";
import { FormAnswersView } from "@/components/forms/FormAnswersView";
import { RecordConversation } from "@/components/records/RecordConversation";
import { RecordWorkPanel } from "@/components/records/RecordWorkPanel";
import { SlaCell, SlaClocks } from "@/components/sla/SlaClocks";
import { Badge, Fact, RecordHeader, RecordLayout, RecordTabs, type RecordTab } from "@/components/ui";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { loadDirectoryChoices } from "@/lib/directory-pages";
import { formatDateTime } from "@/lib/format";
import type { TicketFormView } from "@/lib/forms/types";
import { isId } from "@/lib/incident-pages";
import { inLanguage, type IncidentSettings, type Locale } from "@/lib/incidents";
import type { CustomRecord, RecordComment, RecordType } from "@/lib/records";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/records/[type]/[id]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "records.index" });
  return { title: t("title") };
}

/**
 * One record of a custom type (task K2) on the record page pattern (task U2): staff see its facts,
 * clocks, the work panel and internal notes; the requester sees their own record with the team
 * that has it, never the agent. The work panel is above the tabs Details and Conversation.
 */
export default async function RecordPage({ params }: PageProps<"/[locale]/records/[type]/[id]">) {
  const { locale, type: key, id } = await params;
  setRequestLocale(locale);
  if (!/^[a-z][a-z0-9-]{0,39}$/.test(key) || !isId(id)) notFound();
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/records/${key}/${id}`);
  const t = await getTranslations({ locale, namespace: "records.detail" });
  const tUi = await getTranslations({ locale, namespace: "ui.record" });
  const token = session.data.accessToken;
  const get = <T,>(path: string) => getJsonAs<T>(path, token, tenant);
  const [type, record, comments, form, incidentSettings, choices, format] = await Promise.all([
    get<RecordType>(`/api/v1/record-types/${key}`),
    get<CustomRecord>(`/api/v1/records/${key}/${id}`),
    get<RecordComment[]>(`/api/v1/records/${key}/${id}/comments`),
    get<TicketFormView>(`/api/v1/records/${key}/${id}/form`),
    get<IncidentSettings>("/api/v1/settings/incidents"),
    loadDirectoryChoices(token, tenant, user?.permissions ?? []),
    getDisplayFormat(),
  ]);
  if (!type || !record) notFound();
  const display = { locale, ...format };
  const l = locale as Locale;
  const staff = type.access.read;
  const mine = record.requester?.id === user?.id;
  const typeName = inLanguage(type.name, l);

  // Task T3: working time, with its timer.
  const time = await loadRecordTime({ ticketId: record.id, permissions: staff ? user?.permissions ?? [] : [], token, tenant, csrfToken: session.data.csrfToken, display });
  const tabs: RecordTab[] = [
    {
      key: "details",
      label: tUi("details"),
      content: (
        <>
          <section aria-labelledby="record-facts" className="space-y-3" data-testid="record-facts">
            <h2 id="record-facts" className="text-lg font-semibold">{t("facts")}</h2>
            <dl className="grid gap-x-6 gap-y-3 sm:grid-cols-2 lg:grid-cols-3">
              <Fact label={t("state")}><Localized text={record.stateOfType.name} locale={l} /></Fact>
              <Fact label={t("team")}>{record.group ? <Localized text={record.group.name} locale={l} /> : t("none")}</Fact>
              {staff && <Fact label={t("assignee")}>{record.assignee?.displayName ?? t("nobody")}</Fact>}
              {staff && <Fact label={t("requester")}>{record.requester?.displayName ?? "—"}</Fact>}
              {staff && <Fact label={t("priority")}><span dir="ltr">{`P${record.priority}`}</span></Fact>}
              <Fact label={t("category")}>{record.category ? <Localized text={record.category.path} locale={l} /> : t("none")}</Fact>
              <Fact label={t("created")}>{formatDateTime(new Date(record.createdAt), display)}</Fact>
            </dl>
            {record.awaitingApproval && <p className="font-semibold">{t("awaitingApproval")}</p>}
            {record.description && <p className="whitespace-pre-wrap" dir="auto">{record.description}</p>}
            {record.resolutionNotes && (
              <div>
                <h3 className="font-semibold">{t("resolution")}</h3>
                <p className="whitespace-pre-wrap" dir="auto">{record.resolutionNotes}</p>
              </div>
            )}
          </section>
          {form?.form && <FormAnswersView view={form} attachmentBase={`/bff/api/v1/records/${key}/${id}/attachments`} />}
          {staff && record.sla.length > 0 && <SlaClocks clocks={record.sla} display={display} />}
        </>
      ),
    },
    {
      key: "conversation",
      label: tUi("conversation"),
      count: comments?.length,
      content: (
        <RecordConversation recordType={key} recordId={record.id} initial={comments ?? []} staff={type.access.edit}
          canWrite={record.state !== "Closed" && (type.access.edit || mine)} csrfToken={session.data.csrfToken} display={display} />
      ),
    },
    ...time.tabs,
  ];

  return (
    <article aria-labelledby="record-heading" className="space-y-(--space-gap)" data-layout="wide">
      <RecordHeader client={{ kind: "ticket", id: record.id }} headingId="record-heading" backHref={`/records/${key}`}
        backLabel={typeName.value}
        number={record.number} title={record.title}
        chips={
          <>
            <Badge tone="brand"><Localized text={record.stateOfType.name} locale={l} /></Badge>
            {record.awaitingApproval && <Badge tone="warn">{t("awaitingApprovalShort")}</Badge>}
            {staff && record.sla.length > 0 && <SlaCell clocks={record.sla} display={display} />}
            {time.chip}
          </>
        } />
      <RecordLayout labelledBy="record-heading" sideLabel={tUi("side")}
        main={
          <>
            {(type.access.edit || type.access.assign || (mine && record.nextStates.length > 0)) && (
              <div className="rounded-card border border-line bg-surface p-(--space-card) shadow-card">
                <RecordWorkPanel key={record.etag} record={record} reasons={incidentSettings?.onHoldReasons ?? []} groups={choices.groups ?? []}
                  canAssign={type.access.assign} csrfToken={session.data.csrfToken} />
              </div>
            )}
            {time.timer}
            <RecordTabs label={tUi("tabs")} tabs={tabs} />
          </>
        } />
    </article>
  );
}
