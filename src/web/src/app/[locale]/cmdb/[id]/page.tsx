import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { CiHistory } from "@/components/cmdb/CiHistory";
import { CiDiscoveryPanel } from "@/components/cmdb/CiDiscoveryPanel";
import { CiItemView } from "@/components/cmdb/CiItemView";
import { CiRecordTabs } from "@/components/cmdb/CiRecordTabs";
import { CiTickets } from "@/components/cmdb/CiTickets";
import { CiStatusBadge, FamilyLabel } from "@/components/cmdb/common";
import { Localized } from "@/components/directory/common";
import { MaintenanceWindowLine } from "@/components/events/MaintenanceWindows";
import { RunbookPanel } from "@/components/runbooks/RunbookPanel";
import { Badge, RecordHeader, RecordLayout, SidePanel } from "@/components/ui";
import { getJsonAs } from "@/lib/api";
import type { CiClass, CiDiscovery, CiRelationshipType, CiTicket, ConfigurationItem } from "@/lib/cmdb";
import { getDisplayFormat } from "@/lib/display";
import { loadDirectoryChoices } from "@/lib/directory-pages";
import type { MaintenanceWindow } from "@/lib/events";
import { isId } from "@/lib/incident-pages";
import type { HistoryEntry, Locale } from "@/lib/incidents";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/cmdb/[id]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "cmdb.list" });
  return { title: t("title") };
}

/**
 * One configuration item for staff (task G1) on the record page pattern (task U2): the summary
 * header with its status and class, the tabs (details and attributes, relationships, impact, the
 * relationship map with its list view, tickets, discovery, history) and the maintenance windows
 * covering it in the side panel.
 */
export default async function CiPage({ params }: PageProps<"/[locale]/cmdb/[id]">) {
  const { locale, id } = await params;
  setRequestLocale(locale);
  if (!isId(id)) notFound();
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/cmdb/${id}`);
  const t = await getTranslations({ locale, namespace: "cmdb.list" });
  const tUi = await getTranslations({ locale, namespace: "ui.record" });
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("cmdb.read")) {
    return <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>;
  }
  const token = session.data.accessToken;
  const get = <T,>(path: string) => getJsonAs<T>(path, token, tenant);
  const [item, classes, types, tickets, history, choices, format, discovery, windows] = await Promise.all([
    get<ConfigurationItem>(`/api/v1/cmdb/items/${id}`),
    get<CiClass[]>("/api/v1/cmdb/classes"),
    get<CiRelationshipType[]>("/api/v1/cmdb/relationship-types"),
    get<CiTicket[]>(`/api/v1/cmdb/items/${id}/tickets`),
    get<HistoryEntry[]>(`/api/v1/cmdb/items/${id}/history`),
    loadDirectoryChoices(token, tenant, permissions),
    getDisplayFormat(),
    get<CiDiscovery>(`/api/v1/cmdb/items/${id}/discovery`),
    // Task N2: maintenance windows covering the item (module 22).
    get<MaintenanceWindow[]>(`/api/v1/cmdb/items/${id}/maintenance-windows`),
  ]);
  const tWindows = await getTranslations({ locale, namespace: "events.maintenance" });
  if (!item) notFound();
  const display = { locale, ...format };
  const canManage = permissions.includes("cmdb.manage");

  const side = windows && windows.length > 0 ? (
    <SidePanel title={tWindows("itemPanel")} id="ci-windows-heading">
      <ul className="space-y-1" data-testid="ci-maintenance">
        {windows.map((w) => <li key={w.id ?? `change-${w.changeId}`}><MaintenanceWindowLine window={w} display={display} /></li>)}
      </ul>
    </SidePanel>
  ) : undefined;

  return (
    <article aria-labelledby="ci-heading" className="space-y-(--space-gap)" data-layout="wide">
      <RecordHeader client={{ kind: "configuration-item", id: item.id }} headingId="ci-heading" backHref="/cmdb" backLabel={t("back")} number={item.number} title={item.name}
        chips={
          <>
            <CiStatusBadge status={item.status} />
            <Badge><Localized text={item.class.path} locale={locale as Locale} /></Badge>
            <span className="text-sm text-ink-muted"><FamilyLabel family={item.class.family} /></span>
          </>
        } />
      <RecordLayout labelledBy="ci-heading" sideLabel={tUi("side")} side={side}
        main={
          <CiRecordTabs itemId={item.id} types={types ?? []} classes={classes ?? []} canManage={canManage} csrfToken={session.data.csrfToken} digits={display.digits}
            details={<CiItemView initial={item} classes={classes ?? []} groups={choices.groups} locations={choices.locations} display={display}
              canManage={canManage} csrfToken={session.data.csrfToken} />}
            tickets={<CiTickets tickets={tickets ?? []} display={display} />}
            ticketCount={tickets?.length ?? 0}
            discovery={discovery ? <CiDiscoveryPanel discovery={discovery} attributes={item.attributes} display={display} /> : undefined}
            runbooks={permissions.includes("runbooks.run") ? <RunbookPanel target={{ configurationItemId: item.id }} csrfToken={session.data.csrfToken} display={display} canStart={item.status !== "Retired"} /> : undefined}
            history={<CiHistory entries={history ?? []} display={display} />} />
        } />
    </article>
  );
}
