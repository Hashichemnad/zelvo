"use client";

import { useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { Localized } from "@/components/directory/common";
import { RunView } from "@/components/runbooks/RunView";
import { Badge, buttonClass } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import type { Locale } from "@/i18n/routing";
import { getJson } from "@/lib/client-api";
import { formatNumber, type DateDisplayOptions } from "@/lib/format";
import type { RunbookApproval } from "@/lib/runbooks";

/**
 * What the approver of a run looks at (module 29, task R2): the alerts, the inputs, a dry run of
 * exactly this run, what depends on the configuration item, and the other approval it needs.
 */
export function RunbookApprovalDetails({ approvalId, csrfToken, display }: { approvalId: string; csrfToken: string; display: DateDisplayOptions }) {
  const t = useTranslations("aiApprovals.runbook");
  const tSeverity = useTranslations("events.severities");
  const locale = useLocale() as Locale;
  const [value, setValue] = useState<RunbookApproval | null>(null);
  const [failed, setFailed] = useState(false);

  async function load() {
    setFailed(false);
    try {
      setValue(await getJson<RunbookApproval>(`/v1/ai/approvals/${approvalId}/runbook`));
    } catch {
      setFailed(true);
    }
  }

  if (!value) {
    return (
      <div>
        <button type="button" className={buttonClass("secondary", "sm")} onClick={() => void load()}>{t("show")}</button>
        {failed && <p role="alert" className="text-bad">{t("failed")}</p>}
      </div>
    );
  }
  const { run, impact } = value;
  const n = (x: number) => formatNumber(x, locale, display.digits);
  const affected = impact?.impact.items ?? [];
  return (
    <div className="space-y-3 border-s-2 border-line ps-3" data-testid="runbook-approval">
      <p><Localized text={value.description} locale={locale} /></p>
      {run.inputs.length > 0 && (
        <section>
          <h3 className="font-semibold">{t("inputs")}</h3>
          <dl className="grid gap-x-4 gap-y-1 text-sm sm:grid-cols-[max-content_1fr]">
            {run.inputs.map((i) => (
              <div key={i.key} className="contents"><dt><Localized text={{ en: i.label.en ?? null, ar: i.label.ar ?? null }} locale={locale} /></dt><dd><bdi>{String(run.input[i.key] ?? "—")}</bdi></dd></div>
            ))}
          </dl>
        </section>
      )}
      {value.alerts.length > 0 && (
        <section>
          <h3 className="font-semibold">{t("alerts")}</h3>
          <ul className="space-y-1 text-sm">{value.alerts.map((a) => <li key={a.id}><Badge tone={a.severity === "Critical" ? "bad" : a.severity === "High" ? "warn" : "neutral"}>{tSeverity(a.severity)}</Badge> <bdi>{a.summary}</bdi></li>)}</ul>
        </section>
      )}
      <section>
        <h3 className="font-semibold">{t("impact")}</h3>
        {impact ? (
          <>
            <p className="text-sm">{t("impactCount", { items: affected.length, shownItems: n(affected.length), people: impact.peopleCount, shownPeople: n(impact.peopleCount) })}</p>
            <ul className="flex flex-wrap gap-2 text-sm">{affected.slice(0, 10).map((e) => <li key={e.node.id}><Link href={`/cmdb/${e.node.id}`} className="text-brand underline"><bdi>{e.node.name}</bdi></Link></li>)}</ul>
          </>
        ) : <p className="text-sm">{t("noItem")}</p>}
      </section>
      {value.otherApprovals.length > 0 && (
        <p className="text-sm">{value.otherApprovals.map((o) => o.decidedBy ? t("otherDone", { who: o.decidedBy.displayName ?? "" }) : t(o.permission === "changes.manage" ? "otherChangeManager" : "otherTeam")).join(" ")}</p>
      )}
      <section className="space-y-2">
        <h3 className="font-semibold">{t("preview")}</h3>
        {value.preview ? <RunView initial={value.preview} csrfToken={csrfToken} display={display} headingLevel={3} /> : <p className="text-sm">{t("noPreview")}</p>}
      </section>
    </div>
  );
}
