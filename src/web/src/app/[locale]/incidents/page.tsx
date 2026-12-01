import { getTranslations, setRequestLocale } from "next-intl/server";
import { StaffIncidentTable } from "@/components/incidents/StaffIncidentTable";
import { EmptyState, FilterCheck, FilterPanel, FilterSelect, PageHeader, Pagination, buttonClass } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import type { GroupSummary } from "@/lib/directory";
import { inLanguage, levelName, ticketStates, type IncidentPage, type IncidentSettings, type Locale } from "@/lib/incidents";
import { activeCount, listHref, pick, readListQuery } from "@/lib/list-query";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/incidents">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "incidents" });
  return { title: t("title") };
}

const filterKeys = ["state", "open", "priority", "assignee", "group", "major", "sla"] as const;
const sorts = ["due", "priority", "-priority", "created", "-created", "updated", "-updated", "number", "-number", "title", "-title"];

/** Incidents for staff (incidents.read): every incident of the organisation, with filters (task U2: on the list pattern). */
export default async function IncidentsPage({ params, searchParams }: PageProps<"/[locale]/incidents">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/incidents`);
  const t = await getTranslations({ locale, namespace: "incidents" });
  const query = readListQuery(await searchParams, [...filterKeys, "sort", "page"], 40);
  if (query.sort && !sorts.includes(query.sort)) delete query.sort;

  if (!user?.permissions.includes("incidents.read")) {
    return (
      <section className="space-y-4">
        <h1 className="text-3xl font-bold text-brand">{t("title")}</h1>
        <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>
        <Link href="/my-incidents" className="font-semibold text-brand underline">
          {t("nav.myIncidents")}
        </Link>
      </section>
    );
  }

  const [page, settings, format, groups] = await Promise.all([
    getJsonAs<IncidentPage>(`/api/v1/incidents?${new URLSearchParams({ ...query, pageSize: "25" })}`, session.data.accessToken, tenant),
    getJsonAs<IncidentSettings>("/api/v1/settings/incidents", session.data.accessToken, tenant),
    getDisplayFormat(),
    user.permissions.includes("directory.read")
      ? getJsonAs<GroupSummary[]>("/api/v1/groups", session.data.accessToken, tenant)
      : Promise.resolve(null),
  ]);
  const display = { locale, ...format };
  const sortOnly = pick(query, ["sort"]);

  return (
    <section aria-labelledby="incidents-heading" className="space-y-(--space-gap)">
      <PageHeader
        title={<span id="incidents-heading">{t("title")}</span>}
        description={t("intro")}
        actions={
          <>
            <Link href="/incidents?sla=atRisk&open=true&sort=due" className={buttonClass("secondary")}>{t("filters.atRiskLink")}</Link>
            {user.permissions.includes("incidents.create") && <Link href="/incidents/new" className={buttonClass("primary")}>{t("logIncident")}</Link>}
          </>
        }
      />
      <FilterPanel label={t("filters.label")} active={activeCount(query, filterKeys)} clearHref={listHref("/incidents", sortOnly, {})} keep={sortOnly}>
        <FilterSelect label={t("filters.state")} name="state" value={query.state}>
          <option value="">{t("filters.anyState")}</option>
          {ticketStates.map((state) => <option key={state} value={state}>{t(`states.${state}`)}</option>)}
        </FilterSelect>
        <FilterSelect label={t("filters.priority")} name="priority" value={query.priority}>
          <option value="">{t("filters.anyPriority")}</option>
          {settings?.priorityMatrix.priorities.map((p) => (
            <option key={p.level} value={p.level}>{levelName(settings.priorityMatrix.priorities, p.level, locale as Locale)}</option>
          ))}
        </FilterSelect>
        <FilterSelect label={t("filters.assignee")} name="assignee" value={query.assignee}>
          <option value="">{t("filters.anyone")}</option>
          <option value="me">{t("filters.me")}</option>
          <option value="none">{t("filters.nobody")}</option>
        </FilterSelect>
        <FilterSelect label={t("filters.group")} name="group" value={query.group}>
          <option value="">{t("filters.anyGroup")}</option>
          <option value="mine">{t("filters.myGroups")}</option>
          <option value="none">{t("filters.noGroup")}</option>
          {groups?.map((g) => <option key={g.id} value={g.id}>{inLanguage(g.name, locale as Locale).value}</option>)}
        </FilterSelect>
        <FilterSelect label={t("filters.sla")} name="sla" value={query.sla}>
          <option value="">{t("filters.anySla")}</option>
          <option value="atRisk">{t("filters.slaAtRisk")}</option>
          <option value="breached">{t("filters.slaBreached")}</option>
        </FilterSelect>
        <FilterCheck label={t("filters.openOnly")} name="open" checked={query.open === "true"} />
        <FilterCheck label={t("filters.major")} name="major" checked={query.major === "true"} />
      </FilterPanel>
      {!page ? (
        <p role="alert">{t("unavailable")}</p>
      ) : page.items.length === 0 ? (
        <EmptyState title={t("empty")} />
      ) : (
        <>
          <p className="text-sm text-ink-muted" aria-live="polite">{t("count", { count: page.totalCount })}</p>
          <StaffIncidentTable incidents={page.items} settings={settings} display={display} query={query} />
          <Pagination page={page.page} pageSize={page.pageSize} totalCount={page.totalCount} href={(n) => listHref("/incidents", query, { page: String(n) })} />
        </>
      )}
    </section>
  );
}
