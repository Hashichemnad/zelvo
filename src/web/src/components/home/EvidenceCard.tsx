import { getTranslations } from "next-intl/server";
import { Badge, SectionCard } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import type { DisplayFormat } from "@/lib/display";
import { formatDateTime } from "@/lib/format";
import type { ReportSchedule } from "@/lib/reports";

/** The evidence packs on the homes of executives and administrators (task Q2): when the next one goes out and the last one did. */
export async function EvidenceCard({ token, tenant, locale, display }: { token: string; tenant: string; locale: string; display: DisplayFormat }) {
  const [t, schedules] = await Promise.all([
    getTranslations({ locale, namespace: "home" }), getJsonAs<ReportSchedule[]>("/api/v1/reports/schedules", token, tenant),
  ]);
  const packs = (schedules ?? []).filter((s) => s.report === "Evidence" && s.active);
  const next = packs.map((s) => s.nextRunAt).filter((at) => at !== null).sort()[0];
  const last = packs.map((s) => s.lastRunAt).filter((at) => at !== null).sort().at(-1);
  const when = (iso: string) => <bdi data-volatile>{formatDateTime(new Date(iso), { locale, ...display })}</bdi>;
  return (
    <SectionCard id="home-evidence" title={t("evidence.title")}>
      <div className="space-y-3" data-testid="home-evidence">
        <p className="flex flex-wrap items-center gap-2"><Badge tone={next ? "ok" : "warn"} dot>{t(next ? "evidence.scheduled" : "evidence.notScheduled")}</Badge></p>
        {(next || last) && (
          <dl className="grid grid-cols-[max-content_1fr] gap-x-4 gap-y-1 text-sm">
            {next && <><dt className="text-ink-muted">{t("evidence.next")}</dt><dd>{when(next)}</dd></>}
            {last && <><dt className="text-ink-muted">{t("evidence.last")}</dt><dd>{when(last)}</dd></>}
          </dl>
        )}
        <Link href="/reports/evidence" className="text-sm font-semibold text-brand underline-offset-4 hover:underline">{t("evidence.open")}</Link>
      </div>
    </SectionCard>
  );
}
