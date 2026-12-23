import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { RunbookRecord } from "@/components/runbooks/RunbookRecord";
import { RunbookHistory, RunTable } from "@/components/runbooks/RunbookTables";
import { getJsonAs } from "@/lib/api";
import type { CiClass } from "@/lib/cmdb";
import { selectableNodes, type GroupSummary, type TreeNode } from "@/lib/directory";
import { getDisplayFormat } from "@/lib/display";
import { isId } from "@/lib/incident-pages";
import type { HistoryEntry } from "@/lib/incidents";
import { canSeeRunbooks, type ItemRef, type Paged, type Runbook, type RunbookParts, type RunSummary } from "@/lib/runbooks";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/runbooks/[id]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "runbooks" });
  return { title: t("runbook") };
}

/** One runbook (module 29, task R1): details, steps and their editor, versions with dry run and approval, runs, history. */
export default async function RunbookPage({ params }: PageProps<"/[locale]/runbooks/[id]">) {
  const { locale, id } = await params;
  setRequestLocale(locale);
  if (!isId(id)) notFound();
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/runbooks/${id}`);
  const t = await getTranslations({ locale, namespace: "runbooks" });
  const permissions = user?.permissions ?? [];
  if (!canSeeRunbooks(permissions)) return <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>;
  const canManage = permissions.includes("runbooks.manage");
  const get = <T,>(path: string) => getJsonAs<T>(path, session.data.accessToken, tenant);
  const [runbook, runs, history, parts, classes, groups, format, categories, sources, services] = await Promise.all([
    get<Runbook>(`/api/v1/runbooks/${id}`),
    get<Paged<RunSummary>>(`/api/v1/runbook-runs?runbookId=${id}&pageSize=25`),
    get<HistoryEntry[]>(`/api/v1/runbooks/${id}/history`),
    canManage ? get<RunbookParts>("/api/v1/runbook-parts") : Promise.resolve(null),
    canManage && permissions.includes("cmdb.read") ? get<CiClass[]>("/api/v1/cmdb/classes") : Promise.resolve(null),
    canManage && permissions.includes("directory.read") ? get<GroupSummary[]>("/api/v1/groups") : Promise.resolve(null),
    getDisplayFormat(),
    // Task R2: what triggers can name.
    canManage ? get<TreeNode[]>("/api/v1/categories") : Promise.resolve(null),
    canManage && permissions.includes("connectors.manage") ? get<{ id: string; name: string }[]>("/api/v1/monitoring/sources") : Promise.resolve(null),
    canManage && permissions.includes("cmdb.read") ? get<Paged<ItemRef>>("/api/v1/cmdb/items?family=BusinessService&pageSize=100") : Promise.resolve(null),
  ]);
  if (!runbook) notFound();
  const display = { locale, ...format };
  return (
    <RunbookRecord initial={runbook} parts={parts} canManage={canManage} canApprove={permissions.includes("runbooks.approve")} csrfToken={session.data.csrfToken} display={display}
      classes={(classes ?? []).filter((c) => c.active).map((c) => ({ id: c.id, name: c.path }))} groups={(groups ?? []).map((g) => ({ id: g.id, name: g.name }))}
      triggerChoices={{
        sources: (sources ?? []).map((s) => ({ id: s.id, name: s.name })), classes: (classes ?? []).filter((c) => c.active).map((c) => ({ id: c.id, path: c.path })),
        services: (services?.items ?? []).map((s) => ({ id: s.id, number: s.number, name: s.name })), categories: selectableNodes(categories ?? []).map((c) => ({ id: c.id, name: c.path })),
      }}
      runCount={runs?.totalCount ?? 0} runs={<RunTable runs={runs?.items ?? []} display={display} withRunbook={false} />} history={<RunbookHistory entries={history ?? []} display={display} />} />
  );
}
