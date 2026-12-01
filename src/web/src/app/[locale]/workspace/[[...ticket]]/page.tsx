import { getTranslations, setRequestLocale } from "next-intl/server";
import { conversationEvents, loadIncidentRecord } from "@/components/incidents/IncidentRecord";
import { EmptyState, RecordTabs } from "@/components/ui";
import { AiAssistantPlaceholder } from "@/components/workspace/CustomerPanel";
import { WorkspaceShell } from "@/components/workspace/WorkspaceShell";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { loadDirectoryChoices } from "@/lib/directory-pages";
import { isId, loadAssignees } from "@/lib/incident-pages";
import type { IncidentPage, IncidentSettings } from "@/lib/incidents";
import { requireSignedIn } from "@/lib/signed-in";
import { builtInViews, filtersFrom, filtersQuery, type SavedView } from "@/lib/workspace";

export async function generateMetadata({ params }: PageProps<"/[locale]/workspace/[[...ticket]]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "workspace" });
  return { title: t("title") };
}

/**
 * The agent workspace (module 5, task B4): one screen with the incident list, the open incident
 * and its conversation, and the customer beside it. Everything loads through the public API; the
 * browser moves between incidents and views without reloading the page.
 */
export default async function WorkspacePage({ params, searchParams }: PageProps<"/[locale]/workspace/[[...ticket]]">) {
  const { locale, ticket } = await params;
  setRequestLocale(locale);
  const selectedId = ticket?.[0] && isId(ticket[0]) && ticket.length === 1 ? ticket[0] : null;
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/workspace${selectedId ? `/${selectedId}` : ""}`);
  const t = await getTranslations({ locale, namespace: "workspace" });
  const tUi = await getTranslations({ locale, namespace: "ui.record" });
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("incidents.read")) {
    return (
      <section className="space-y-4">
        <h1 className="text-3xl font-bold text-brand">{t("title")}</h1>
        <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>
      </section>
    );
  }

  const raw = await searchParams;
  const asked = filtersFrom(raw);
  const filters = Object.keys(asked).length > 0 ? asked : builtInViews[0]!.filters;
  const pageNumber = Math.max(1, Math.min(100_000, Number(typeof raw.page === "string" ? raw.page : "1") || 1));
  const token = session.data.accessToken;
  const get = <T,>(path: string) => getJsonAs<T>(path, token, tenant);

  const [page, settings, views, choices, assignees, format] = await Promise.all([
    get<IncidentPage>(`/api/v1/incidents?${filtersQuery(filters, pageNumber)}`),
    get<IncidentSettings>("/api/v1/settings/incidents"),
    get<SavedView[]>("/api/v1/workspace/views"),
    loadDirectoryChoices(token, tenant, permissions),
    permissions.includes("incidents.assign") ? loadAssignees(token, tenant) : Promise.resolve(null),
    getDisplayFormat(),
  ]);
  const display = { locale, ...format };
  const groups = choices.groups ?? [];

  let detail: React.ReactNode = <EmptyState title={t("detail.none")} />;
  let aside: React.ReactNode = <AiAssistantPlaceholder />;
  if (selectedId) {
    // Task U2: the record pane on the record page pattern, conversation first.
    const record = await loadIncidentRecord({ id: selectedId, locale, token, tenant, csrfToken: session.data.csrfToken, permissions, view: "workspace" });
    if (!record) {
      detail = <p role="alert">{t("detail.notFound")}</p>;
    } else {
      const { incident } = record;
      detail = (
        <article aria-labelledby="ticket-heading" className="space-y-(--space-gap)" data-testid="workspace-detail">
          <header className="space-y-2 rounded-card border border-line bg-surface p-(--space-card) shadow-card" data-testid="record-header">
            <div className="flex flex-wrap items-start justify-between gap-3">
              <p className="font-mono text-sm text-ink-muted" dir="ltr" data-testid="record-number">{incident.number}</p>
              <div className="flex flex-wrap items-center gap-2">{record.actions}</div>
            </div>
            <h2 id="ticket-heading" className="text-2xl font-bold text-ink" dir="auto">{incident.title}</h2>
            <div className="flex flex-wrap items-center gap-2" data-testid="record-chips">{record.chips}</div>
            {incident.description && <p className="whitespace-pre-wrap text-ink-muted" dir="auto">{incident.description}</p>}
          </header>
          {record.work}
          <RecordTabs key={incident.id} label={tUi("tabs")} tabs={record.tabs} revealOn={conversationEvents} />
        </article>
      );
      aside = record.side;
    }
  }

  return (
    <WorkspaceShell
      page={page}
      filters={filters}
      views={views ?? []}
      selectedId={selectedId}
      settings={settings}
      groups={groups}
      categories={choices.categories}
      locations={choices.locations}
      assignees={assignees}
      permissions={permissions}
      csrfToken={session.data.csrfToken}
      display={display}
      detail={detail}
      aside={aside}
    />
  );
}
