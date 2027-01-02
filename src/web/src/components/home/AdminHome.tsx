import { getTranslations } from "next-intl/server";
import { Badge, PageHeader, SectionCard, buttonClass, type BadgeTone } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import type { AiUsage } from "@/lib/ai";
import { getHealth, getJsonAs, type HealthStatus } from "@/lib/api";
import { formatDateTime, formatNumber } from "@/lib/format";
import type { LicenseState } from "@/lib/license";
import type { MalwareDefinitionsState } from "@/lib/malware-definitions";
import { isAdministrator } from "@/lib/navigation";
import type { RunbookAutomationSummary } from "@/lib/runbooks";
import type { SetupState } from "@/lib/reports";
import type { CurrentUser } from "@/lib/api";
import type { DisplayFormat } from "@/lib/display";
import type { HomeKind } from "@/lib/home";
import { EvidenceCard } from "./EvidenceCard";
import { HomeSwitch } from "./HomeParts";

interface AuditEntry {
  sequence: number;
  occurredAt: string;
  category: string;
  action: string;
  actor: { type: string; name: string | null; erased?: boolean };
  entityType: string | null;
}

const healthTone: Record<HealthStatus, BadgeTone> = { Healthy: "ok", Degraded: "warn", Unhealthy: "bad" };
const healthKey: Record<HealthStatus, "healthy" | "degraded" | "unhealthy"> = { Healthy: "healthy", Degraded: "degraded", Unhealthy: "unhealthy" };

/**
 * The admin home (task U4, UI-4): what an administrator checks first. The setup wizard's progress,
 * the license and its modules, the installation's health, the malware definitions' age, missing
 * translations, this month's AI spending and the latest audit events. Each tile only for those
 * whose permissions hold it; every figure links to the page where it is handled.
 */
export async function AdminHome({ user, token, tenant, locale, display, homes }: { user: CurrentUser | null; token: string; tenant: string; locale: string; display: DisplayFormat; homes: HomeKind[] }) {
  const [t, tStatus] = await Promise.all([
    getTranslations({ locale, namespace: "admin" }),
    getTranslations({ locale, namespace: "status" }),
  ]);
  const p = user?.permissions ?? [];
  if (!isAdministrator(p)) {
    return (
      <>
        <PageHeader title={t("title")} />
        <p role="alert" data-testid="admin-no-access">{t("noAccess")}</p>
      </>
    );
  }
  const has = (permission: string) => p.includes(permission);
  const installation = has("installation.manage") || has("settings.manage");
  const [setup, license, health, definitions, missing, ai, audit, automation] = await Promise.all([
    has("setup.manage") ? getJsonAs<SetupState>("/api/v1/setup", token, tenant) : null,
    has("installation.manage") ? getJsonAs<LicenseState>("/api/v1/license", token, tenant) : null,
    installation ? getHealth() : null,
    has("installation.manage") ? getJsonAs<MalwareDefinitionsState>("/api/v1/malware-definitions", token, tenant).catch(() => null) : null,
    has("translations.read") ? getJsonAs<{ totalCount: number }>("/api/v1/translations/missing?pageSize=1", token, tenant) : null,
    has("ai.manage") ? getJsonAs<AiUsage>("/api/v1/ai/usage", token, tenant) : null,
    has("audit.read") ? getJsonAs<{ items: AuditEntry[] }>("/api/v1/audit/events?pageSize=25", token, tenant) : null,
    // Task R2: automatic runs of runbooks.
    has("runbooks.manage") ? getJsonAs<RunbookAutomationSummary>("/api/v1/runbook-automation", token, tenant) : null,
  ]);
  const digits = display.digits;
  const n = (value: number) => formatNumber(value, locale, digits);
  const when = (iso: string) => formatDateTime(new Date(iso), { locale, ...display });
  const link = "text-sm font-semibold text-brand underline-offset-4 hover:underline";

  const licensedModules = license?.modules.filter((m) => m.licensed).length ?? 0;
  const builtAt = definitions?.loaded.dailyBuiltAt ?? null;
  const now = new Date();
  const definitionDays = builtAt ? Math.max(0, Math.floor((now.getTime() - new Date(builtAt).getTime()) / 86_400_000)) : null;
  // Viewing the audit log is itself audited; the admin home's own views are left out of the list.
  const events = (audit?.items ?? []).filter((e) => e.category !== "View").slice(0, 8);
  const usd = (value: number) => new Intl.NumberFormat(locale === "ar" ? "ar-AE" : "en-GB", { style: "currency", currency: "USD", numberingSystem: digits, maximumFractionDigits: 2 }).format(value);

  return (
    <div className="space-y-(--space-gap)" data-testid="admin-home">
      <PageHeader
        title={t("title")}
        description={t("intro")}
        actions={
          <div className="flex flex-wrap items-center gap-2">
            {homes.length > 1 ? <HomeSwitch homes={homes} current="admin" /> : null}
            <Link href="/settings" className={buttonClass("primary", "sm")}>{t("allSettings")}</Link>
          </div>
        }
      />
      <div className="grid gap-(--space-gap) md:grid-cols-2 xl:grid-cols-3">
        {setup && (
          <SectionCard id="admin-setup" title={t("setup.title")}>
            <div className="space-y-3" data-testid="admin-setup">
              <p className="flex flex-wrap items-center gap-2">
                <Badge tone={setup.completedAt ? "ok" : "warn"} dot>{setup.completedAt ? t("setup.done") : t("setup.open")}</Badge>
                <span>{t("setup.progress", { done: n(setup.finished), total: n(setup.total) })}</span>
              </p>
              <div className="h-2 overflow-hidden rounded-pill bg-surface-muted" role="progressbar" aria-label={t("setup.title")}
                aria-valuemin={0} aria-valuemax={setup.total} aria-valuenow={setup.finished} aria-valuetext={t("setup.progress", { done: n(setup.finished), total: n(setup.total) })}>
                <div className="h-full bg-brand" style={{ width: `${setup.total ? Math.round((setup.finished / setup.total) * 100) : 0}%` }} />
              </div>
              <Link href="/setup" className={link}>{setup.completedAt ? t("setup.review") : t("setup.continue")}</Link>
            </div>
          </SectionCard>
        )}
        {license && (
          <SectionCard id="admin-license" title={t("license.title")}>
            <div className="space-y-3" data-testid="admin-license">
              <p className="flex flex-wrap items-center gap-2">
                <Badge tone={license.problem ? "bad" : license.activated ? "ok" : "warn"} dot>
                  {license.problem ? t("license.problem") : license.activated ? t("license.active") : t("license.inactive")}
                </Badge>
                <span>{tStatus(`licenseModes.${license.kind}`)}</span>
              </p>
              <dl className="grid grid-cols-[max-content_1fr] gap-x-4 gap-y-1 text-sm">
                <dt className="text-ink-muted">{t("license.modules")}</dt>
                <dd>{t("license.modulesOf", { licensed: n(licensedModules), total: n(license.modules.length) })}</dd>
                <dt className="text-ink-muted">{t("license.version")}</dt>
                <dd><bdi dir="ltr">{license.installedVersion}</bdi></dd>
              </dl>
              <Link href="/settings/license" className={link}>{t("license.open")}</Link>
            </div>
          </SectionCard>
        )}
        {installation && (
          <SectionCard id="admin-health" title={t("health.title")}>
            <div className="space-y-3" data-testid="admin-health">
              {health === null ? (
                <p><Badge tone="bad" dot>{tStatus("unhealthy")}</Badge> {tStatus("apiUnreachable")}</p>
              ) : (
                <>
                  <p className="flex flex-wrap items-center gap-2">
                    <Badge tone={healthTone[health.status]} dot>{tStatus(healthKey[health.status])}</Badge>
                    <span>{health.status === "Healthy" ? tStatus("allHealthy") : tStatus("someUnhealthy")}</span>
                  </p>
                  {health.checks.some((c) => c.status !== "Healthy") && (
                    <ul className="space-y-1 text-sm">
                      {health.checks.filter((c) => c.status !== "Healthy").map((c) => (
                        <li key={c.name} className="flex flex-wrap items-center gap-2">
                          <Badge tone={healthTone[c.status]}>{tStatus(healthKey[c.status])}</Badge>
                          <span>{tStatus.has(`services.${c.name}`) ? tStatus(`services.${c.name}` as never) : <bdi dir="ltr">{c.name}</bdi>}</span>
                        </li>
                      ))}
                    </ul>
                  )}
                </>
              )}
              <Link href="/system-status" className={link}>{t("health.open")}</Link>
            </div>
          </SectionCard>
        )}
        {definitions && (
          <SectionCard id="admin-definitions" title={t("definitions.title")}>
            <div className="space-y-3" data-testid="admin-definitions">
              <p className="flex flex-wrap items-center gap-2">
                <Badge tone={!definitions.scanningEnabled ? "neutral" : definitions.outdated ? "bad" : "ok"} dot>
                  {!definitions.scanningEnabled ? t("definitions.off") : definitions.outdated ? t("definitions.outdated") : t("definitions.current")}
                </Badge>
                <span>{definitionDays === null ? t("definitions.unknown") : t("definitions.age", { days: definitionDays, shown: n(definitionDays) })}</span>
              </p>
              <p className="text-sm text-ink-muted">{t("definitions.warning", { days: definitions.warningDays, shown: n(definitions.warningDays) })}</p>
              <Link href="/settings/updates/malware-definitions" className={link}>{t("definitions.open")}</Link>
            </div>
          </SectionCard>
        )}
        {has("evidence.read") && <EvidenceCard token={token} tenant={tenant} locale={locale} display={display} />}
        {automation && (
          <SectionCard id="admin-automation" title={t("automation.title")}>
            <div className="space-y-3" data-testid="admin-automation">
              <p className="flex flex-wrap items-center gap-2">
                <Badge tone={automation.pauseAll || automation.paused.length > 0 ? "warn" : "ok"} dot>{t(automation.pauseAll ? "automation.pausedAll" : automation.paused.length > 0 ? "automation.pausedSome" : "automation.running")}</Badge>
                <span data-volatile>{t("automation.lastHour", { count: automation.runsLastHour, shown: n(automation.runsLastHour), limit: n(automation.runsPerHour) })}</span>
              </p>
              {automation.paused.length > 0 && (
                <ul className="space-y-1 text-sm">
                  {automation.paused.slice(0, 5).map((r) => (
                    <li key={r.id}><Link href={`/runbooks/${r.id}`} className={link}>{(locale === "ar" ? r.name.ar ?? r.name.en : r.name.en ?? r.name.ar) ?? r.number}</Link>{r.afterFailures && <> — {t("automation.afterFailures")}</>}</li>
                  ))}
                </ul>
              )}
              <Link href="/settings/automation" className={link}>{t("automation.open")}</Link>
            </div>
          </SectionCard>
        )}
        {missing && (
          <SectionCard id="admin-translations" title={t("translations.title")}>
            <div className="space-y-3" data-testid="admin-translations">
              <p className="flex flex-wrap items-center gap-2">
                <Badge tone={missing.totalCount === 0 ? "ok" : "warn"} dot>{missing.totalCount === 0 ? t("translations.none") : t("translations.some")}</Badge>
                <span>{t("translations.count", { count: missing.totalCount, shown: n(missing.totalCount) })}</span>
              </p>
              <Link href="/settings/translations" className={link}>{t("translations.open")}</Link>
            </div>
          </SectionCard>
        )}
        {ai && (
          <SectionCard id="admin-ai" title={t("ai.title")}>
            <div className="space-y-3" data-testid="admin-ai">
              <p className="text-2xl font-bold"><bdi>{usd(ai.totals.costUsd)}</bdi></p>
              <p className="text-sm">{t("ai.calls", { count: ai.totals.calls, shown: n(ai.totals.calls) })}</p>
              {ai.budget && ai.budget.state !== "NoLimit" ? (
                <p className="flex flex-wrap items-center gap-2 text-sm">
                  <Badge tone={ai.budget.state === "Reached" ? "bad" : ai.budget.state === "Warning" ? "warn" : "ok"} dot>{t(`ai.budget.${ai.budget.state === "Reached" ? "exceeded" : ai.budget.state === "Warning" ? "warning" : "within"}`)}</Badge>
                  <span>{t("ai.ofLimit", { limit: usd(ai.budget.monthlyLimitUsd), percent: n(Math.round(ai.budget.percent ?? 0)) })}</span>
                </p>
              ) : <p className="text-sm text-ink-muted">{t("ai.noLimit")}</p>}
              <Link href="/settings/ai/usage" className={link}>{t("ai.open")}</Link>
            </div>
          </SectionCard>
        )}
      </div>
      {audit && (
        <SectionCard id="admin-audit" title={t("audit.title")}>
          {events.length === 0 ? <p className="text-ink-muted">{t("audit.empty")}</p> : (
            <ol className="divide-y divide-line" data-testid="admin-audit">
              {events.map((e) => (
                <li key={e.sequence} className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1 py-(--space-row)">
                  <span className="min-w-0">
                    <code className="text-sm font-semibold" dir="ltr">{e.action}</code>
                    <span className="text-sm text-ink-muted"> · {e.actor.erased ? t("audit.erased") : e.actor.name ? <bdi>{e.actor.name}</bdi> : t(`audit.actors.${e.actor.type === "User" ? "user" : e.actor.type === "System" ? "system" : "other"}`)}</span>
                  </span>
                  <time dateTime={e.occurredAt} className="text-sm text-ink-muted">{when(e.occurredAt)}</time>
                </li>
              ))}
            </ol>
          )}
        </SectionCard>
      )}
    </div>
  );
}
