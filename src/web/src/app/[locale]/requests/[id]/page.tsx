import { loadRecordTime } from "@/components/time/RecordTime";
import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { FormAnswersView } from "@/components/forms/FormAnswersView";
import { BundleLink, BundleParts, RequestAttachments, RequestFacts, RequestProgress, RequestWorkPanel } from "@/components/catalog/ServiceRequests";
import { SlaCell, SlaClocks } from "@/components/sla/SlaClocks";
import { ExportPdfButton } from "@/components/ExportPdfButton";
import { CancelApprovalButton, RequestApprovals } from "@/components/workflows/Approvals";
import { TicketCiPanel } from "@/components/cmdb/TicketCiPanel";
import { RequestTasksPanel } from "@/components/catalog/RequestTasks";
import { StateBadge } from "@/components/incidents/StateBadge";
import { Badge, RecordHeader, RecordLayout, RecordTabs, type RecordTab } from "@/components/ui";
import type { RequestTask } from "@/lib/catalog";
import { PaymentPanel } from "@/components/payments/PaymentPanel";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import type { GroupSummary } from "@/lib/directory";
import { isId } from "@/lib/incident-pages";
import type { Person } from "@/lib/incidents";
import { loadRequest } from "@/lib/request-pages";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/requests/[id]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "catalog.requests" });
  return { title: t("title") };
}

/**
 * One service request for staff on the record page pattern (task U2): the header with state, SLA
 * and the PDF; the work panel (approval, assignment and state) above the tabs Details (progress,
 * facts, clocks, answers, files, fee), Tasks and approvals, and Related (the bundle's parts); the
 * configuration items in the side panel.
 */
export default async function RequestPage({ params }: PageProps<"/[locale]/requests/[id]">) {
  const { locale, id } = await params;
  setRequestLocale(locale);
  if (!isId(id)) notFound();
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/requests/${id}`);
  const t = await getTranslations({ locale, namespace: "catalog.requests" });
  const tApprovals = await getTranslations({ locale, namespace: "approvals" });
  const tUi = await getTranslations({ locale, namespace: "ui.record" });
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("requests.read")) {
    return <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>;
  }
  const token = session.data.accessToken;
  const csrfToken = session.data.csrfToken;
  const [data, assignees, groups, tasks] = await Promise.all([
    loadRequest(id, token, tenant, locale),
    permissions.includes("requests.assign") ? getJsonAs<Person[]>("/api/v1/service-requests/assignees", token, tenant) : Promise.resolve(null),
    permissions.includes("directory.read") ? getJsonAs<GroupSummary[]>("/api/v1/groups", token, tenant) : Promise.resolve(null),
    getJsonAs<RequestTask[]>(`/api/v1/service-requests/${encodeURIComponent(id)}/tasks`, token, tenant),
  ]);
  const { request, settings, attachments, form, display, documentNames, approvals, payments } = data;
  if (!request) {
    return (
      <section className="space-y-4">
        <p role="alert">{t("notFound")}</p>
        <Link href="/requests" className="font-semibold text-brand underline">{t("backToList")}</Link>
      </section>
    );
  }
  const mayWork = permissions.includes("requests.edit") || permissions.includes("requests.assign");

  // Task T3: working time, with its timer.
  const time = await loadRecordTime({ ticketId: request.id, permissions: permissions, token, tenant, csrfToken: csrfToken, display });
  const tabs: RecordTab[] = [
    {
      key: "details",
      label: tUi("details"),
      content: (
        <>
          <RequestProgress request={request} />
          <RequestFacts request={request} display={display} settings={settings} basePath="/requests" />
          {request.sla.length > 0 && <SlaClocks clocks={request.sla} display={display} />}
          {form && <FormAnswersView view={form} attachmentBase={`/bff/api/v1/service-requests/${request.id}/attachments`} />}
          <RequestAttachments requestId={request.id} attachments={attachments} documentNames={documentNames} />
          <PaymentPanel payments={payments} mayPay={false} mayRefund={permissions.includes("payments.refund")} display={display} csrfToken={csrfToken} />
        </>
      ),
    },
    {
      key: "tasks",
      label: t("list.tasksTab"),
      count: (tasks?.length ?? 0) + approvals.length,
      content: (
        <>
          <RequestTasksPanel tasks={tasks ?? []} display={display} csrfToken={csrfToken} />
          <RequestApprovals processes={approvals} display={display} />
        </>
      ),
    },
  ];
  if (request.isBundle && request.parts?.length) {
    tabs.push({ key: "related", label: tUi("related"), count: request.parts.length, content: <BundleParts request={request} basePath="/requests" /> });
  }
  tabs.push(...time.tabs);

  return (
    <article aria-labelledby="request-heading" className="space-y-(--space-gap)" data-layout="wide">
      <RecordHeader client={{ kind: "ticket", id: request.id }} headingId="request-heading" backHref="/requests" backLabel={t("backToList")} number={request.number} title={request.title}
        chips={
          <>
            <StateBadge state={request.state} />
            {request.awaitingApproval && <Badge tone="warn">{t("bundle.approval")}</Badge>}
            {request.sla.length > 0 && <SlaCell clocks={request.sla} display={display} />}
            {time.chip}
          </>
        }
        actions={<ExportPdfButton path={`/service-requests/${request.id}`} csrfToken={csrfToken} />}
        summary={request.bundle ? <BundleLink request={request} basePath="/requests" /> : undefined} />
      <RecordLayout labelledBy="request-heading" sideLabel={tUi("side")}
        main={
          <>
            {request.awaitingApproval && <p role="status" className="rounded-card border border-line bg-surface-muted p-3 font-semibold">{tApprovals("awaitingStaff")}</p>}
            {request.awaitingApproval && permissions.includes("requests.edit") && (
              <CancelApprovalButton requestId={request.id} csrfToken={csrfToken} requester={false} />
            )}
            {mayWork && (
              <div className="rounded-card border border-line bg-surface p-(--space-card) shadow-card">
                <RequestWorkPanel request={request} settings={settings} groups={groups ?? []} assignees={assignees} permissions={permissions} csrfToken={csrfToken} />
              </div>
            )}
            {time.timer}
            <RecordTabs label={tUi("tabs")} tabs={tabs} />
          </>
        }
        side={
          /* Task G1: the configuration items the request is about. */
          <TicketCiPanel ticketId={request.id} kind="service-requests" canEdit={permissions.includes("requests.edit")} canOpenItems={permissions.includes("cmdb.read")}
            canScan={permissions.includes("assets.read")} csrfToken={csrfToken} />
        } />
    </article>
  );
}
