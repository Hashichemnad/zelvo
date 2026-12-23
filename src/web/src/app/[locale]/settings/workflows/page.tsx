import { getTranslations, setRequestLocale } from "next-intl/server";
import { WorkflowRulesPanel } from "@/components/workflows/WorkflowRulesPanel";
import { getJsonAs } from "@/lib/api";
import type { ServiceSummary } from "@/lib/catalog";
import type { Department, GroupSummary, Role, TreeNode } from "@/lib/directory";
import type { Paged, RunbookSummary } from "@/lib/runbooks";
import { requireSignedIn } from "@/lib/signed-in";
import type { PlainLanguageAvailability, RestConnectorOperations, ScriptChoice, WorkflowRule } from "@/lib/workflows";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/workflows">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "settings.sections.workflows" });
  return { title: t("title") };
}

/** Settings → Workflow rules (task C3, module 10): the no-code when / if / then builder. */
export default async function WorkflowsPage({ params }: PageProps<"/[locale]/settings/workflows">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/workflows`);
  const [t, tSettings] = await Promise.all([
    getTranslations({ locale, namespace: "workflows" }),
    getTranslations({ locale, namespace: "settings" }),
  ]);
  const allowed = user?.permissions.includes("workflows.manage") ?? false;
  const get = <T,>(path: string) => getJsonAs<T>(path, session.data.accessToken, tenant);
  const [rules, services, categories, locations, groups, departments, roles, connectors, customerGroups, plainLanguage] = allowed
    ? await Promise.all([
        get<WorkflowRule[]>("/api/v1/workflow-rules"),
        get<ServiceSummary[]>("/api/v1/catalog/services"),
        get<TreeNode[]>("/api/v1/categories"),
        get<TreeNode[]>("/api/v1/locations"),
        get<GroupSummary[]>("/api/v1/groups"),
        get<Department[]>("/api/v1/departments"),
        get<Role[]>("/api/v1/roles"),
        // Task E7: REST connectors for "call a connector".
        get<RestConnectorOperations[]>("/api/v1/connectors/rest/operations"),
        // Task K1: customer groups for conditions, and whether rules can be described in plain language.
        get<{ id: string; name: { en: string | null; ar: string | null }; active: boolean }[]>("/api/v1/sla/customer-groups"),
        get<PlainLanguageAvailability>("/api/v1/workflow-rules/plain-language"),
      ])
    : [null, null, null, null, null, null, null, null, null, null];
  return (
    <section aria-labelledby="settings-heading" className="space-y-4">
      {!rules ? (
        <p role="alert">{tSettings(user ? "noAccess" : "unavailable")}</p>
      ) : (
        <>
          <p className="max-w-2xl">{t("intro")}</p>
          <WorkflowRulesPanel initialRules={rules} csrfToken={session.data.csrfToken} plainLanguage={plainLanguage ?? { available: false, reason: "ai-off" }}
            choices={{ services: services ?? [], categories: categories ?? [], locations: locations ?? [], groups: groups ?? [], departments: departments ?? [], roles: roles ?? [], connectors: connectors ?? [], customerGroups: customerGroups ?? [],
              scripts: (await getJsonAs<ScriptChoice[]>("/api/v1/script-choices", session.data.accessToken, tenant)) ?? [],
              runbooks: (user?.permissions ?? []).some((p) => p.startsWith("runbooks.")) ? ((await getJsonAs<Paged<RunbookSummary>>("/api/v1/runbooks?pageSize=100", session.data.accessToken, tenant))?.items ?? []) : [],
              customTypes: (await getJsonAs<{ id: string; name: { en: string | null; ar: string | null } }[]>("/api/v1/record-types", session.data.accessToken, tenant)) ?? [] }} />
        </>
      )}
    </section>
  );
}
