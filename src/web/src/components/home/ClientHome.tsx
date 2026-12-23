import { getTranslations } from "next-intl/server";
import { PageHeader, buttonClass } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs, type CurrentUser } from "@/lib/api";
import type { DateDisplayOptions } from "@/lib/format";
import type { HomeKind } from "@/lib/home";
import type { OverviewReport } from "@/lib/reports";
import { FigureTile, HomeSection, HomeSwitch } from "./HomeParts";

/**
 * The home of a client's administrator (module 30, task T2): their own client's tickets, service
 * levels and happiness of the last 30 days, approvals waiting for them, its people and its status
 * page. The API answers with nothing of the organisation or of another client.
 */
export async function ClientHome({ user, token, tenant, locale, display, homes }: {
  user: CurrentUser; token: string; tenant: string; locale: string; display: DateDisplayOptions; homes: HomeKind[];
}) {
  const t = await getTranslations({ locale, namespace: "home" });
  const has = (permission: string) => user.permissions.includes(permission);
  const get = <T,>(path: string) => getJsonAs<T>(path, token, tenant);
  const [overview, people, approvals] = await Promise.all([
    get<OverviewReport>("/api/v1/reports/overview"),
    has("users.read") ? get<{ totalCount: number }>("/api/v1/users?status=Active&pageSize=1") : null,
    get<{ totalCount: number }>("/api/v1/approvals?state=Pending&pageSize=1"),
  ]);
  const round = (value: number | null | undefined) => (value === null || value === undefined ? null : Math.round(value));
  const below = (value: number | null | undefined, target: number | undefined) => (typeof value === "number" && target !== undefined && value < target ? "warn" as const : "neutral" as const);
  const percent = locale === "ar" ? "٪" : "%";
  return (
    <div className="space-y-(--space-gap)" data-testid="client-home">
      <PageHeader title={t("client.title")} description={t("client.intro")} actions={homes.length > 1 ? <HomeSwitch homes={homes} current="client" /> : undefined} />
      <HomeSection id="client-figures" title={t("client.figures")} allHref="/reports" allLabel={t("client.reports")}>
        <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
          <FigureTile label={t("client.open")} value={overview?.open ?? null} href="/reports/backlog" display={display} testId="client-open" />
          <FigureTile label={t("client.resolved")} value={overview?.resolved ?? null} href="/reports/volumes" display={display} />
          <FigureTile label={t("client.sla")} value={round(overview?.resolutionPercent)} unit={percent} tone={below(overview?.resolutionPercent, overview?.targets.slaTargetPercent)} href="/reports/sla" display={display} />
          <FigureTile label={t("client.happiness")} value={round(overview?.happinessPercent)} unit={percent} tone={below(overview?.happinessPercent, overview?.targets.happinessTargetPercent)} href="/reports/happiness" display={display} />
        </div>
      </HomeSection>
      <div className="grid gap-3 sm:grid-cols-2">
        <FigureTile label={t("figures.approvalsWaiting")} value={approvals?.totalCount ?? null} tone={approvals && approvals.totalCount > 0 ? "warn" : "neutral"} href="/approvals" display={display} />
        {has("users.read") && <FigureTile label={t("client.people")} value={people?.totalCount ?? null} href="/settings/users" display={display} testId="client-people" />}
      </div>
      <p className="flex flex-wrap gap-2">
        {has("users.manage") && <Link href="/settings/users" className={buttonClass("secondary")}>{t("client.addPerson")}</Link>}
        {has("statuspage.manage") && <Link href="/status-page" className={buttonClass("secondary")}>{t("client.statusPage")}</Link>}
      </p>
    </div>
  );
}
