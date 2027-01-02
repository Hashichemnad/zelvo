import { Fragment } from "react";
import { getTranslations } from "next-intl/server";
import { CircleAlert, CircleCheck, CircleHelp } from "lucide-react";
import { Badge, SectionCard } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import type { EvidenceApproval, EvidenceReport, EvidenceSample, EvidenceSection } from "@/lib/evidence";
import { formatDateTime } from "@/lib/format";
import { formatDay, formatFigure, nameIn, type ReportDisplay } from "@/lib/reports";
import { VerifyAuditButton } from "./VerifyAuditButton";

const cell = "border-b border-line px-3 py-(--space-row) text-start align-top";
const table = "w-full border-collapse text-start text-sm [&_thead_th]:bg-surface-muted [&_thead_th]:font-semibold [&_thead_th]:text-ink-muted [&_tbody_tr:hover]:bg-surface-muted";

/**
 * The ISO/IEC 20000-1 evidence of a period (task Q2): the audit log's verification, then a card per
 * section with its clauses, figures, and sample records with who reviewed or approved them.
 */
export async function EvidenceView({ report, display, canVerify }: { report: EvidenceReport; display: ReportDisplay & { timeZone: string }; canVerify: boolean }) {
  const t = await getTranslations({ locale: display.locale, namespace: "reports" });
  const n = (value: number) => formatFigure(value, display);
  const when = (at: string) => formatDateTime(new Date(at), display);
  const word = (group: string, key: string) => (t.has(`evidence.${group}.${key}` as never) ? t(`evidence.${group}.${key}` as never) : key);
  const comma = display.locale === "ar" ? "، " : ", ";
  // Each part on its own, so a Latin name does not pull the day of an Arabic date out of place.
  const value = (figure: EvidenceSection["figures"][number]) =>
    figure.value === null ? t("labels.noData")
      : figure.unit === "Percent" ? `${n(figure.value)} %`
        : figure.unit === "Count" ? n(figure.value)
          : t(figure.unit === "Minutes" ? "evidence.minutes" : "evidence.hours", { value: n(figure.value) });
  const decision = (approval: EvidenceApproval) => {
    const who = [approval.by, approval.at && when(approval.at)].filter((part): part is string => !!part);
    return (
      <li key={`${approval.action}-${approval.at}`}>
        <span className="font-semibold">{word("actions", approval.action)}</span>{who.map((part, i) => <Fragment key={part}>{i === 0 ? ": " : comma}<bdi>{part}</bdi></Fragment>)}
        {approval.note && <span className="block text-ink-muted" dir="auto">{approval.note}</span>}
      </li>
    );
  };
  const record = (sample: EvidenceSample) => {
    const text = <>{sample.number && <bdi dir="ltr" className="whitespace-nowrap">{sample.number}</bdi>}{sample.number && " "}<bdi>{nameIn(sample.title, display.locale)}</bdi></>;
    return (
      <>
        {sample.path ? <Link href={`/${sample.path}`} className="inline-block min-h-[24px] font-semibold text-brand underline-offset-4 hover:underline">{text}</Link> : <span className="font-semibold">{text}</span>}
        <span className="block text-xs text-ink-muted">{word("kinds", sample.kind)}</span>
      </>
    );
  };
  const { audit } = report;
  const AuditIcon = !audit ? CircleHelp : audit.valid ? CircleCheck : CircleAlert;

  return (
    <div className="space-y-(--space-gap)" data-testid="evidence-report">
      <p className="text-sm">{t("period", { from: formatDay(report.from, display), to: formatDay(report.to, display) })}</p>
      <p>{t("evidence.intro")}</p>
      <section aria-labelledby="evidence-integrity" data-testid="evidence-audit" data-state={!audit ? "never" : audit.valid ? "valid" : "invalid"}
        className={`space-y-2 rounded-card border border-s-4 border-line bg-surface p-(--space-card) text-ink shadow-card ${!audit ? "border-s-warn" : audit.valid ? "border-s-ok" : "border-s-bad"}`}>
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h2 id="evidence-integrity" className="font-semibold">{t("evidence.sections.audit")}</h2>
          {canVerify && <VerifyAuditButton />}
        </div>
        <p className={`flex items-start gap-2 ${audit && !audit.valid ? "font-semibold text-bad" : ""}`} role={audit && !audit.valid ? "alert" : undefined}>
          <AuditIcon aria-hidden="true" className="mt-0.5 size-5 shrink-0" />
          <span>
            {!audit ? t("evidence.auditNever")
              : audit.valid ? t("evidence.auditValid", { count: n(audit.eventsChecked), date: when(audit.verifiedAt) })
                : t("evidence.auditBroken", { sequence: n(audit.firstInvalidSequence ?? 0), date: when(audit.verifiedAt) })}
            {audit?.verifiedBy && <> {t("evidence.verifiedBy", { name: audit.verifiedBy })}</>}
          </span>
        </p>
        <p className="text-sm text-ink-muted">{t("evidence.packHint")}</p>
      </section>
      <nav aria-label={t("evidence.contents")}>
        <ul className="flex flex-wrap gap-2 text-sm">
          {report.sections.map((s) => (
            <li key={s.key}>
              <a href={`#evidence-${s.key}`} className="inline-flex min-h-[28px] items-center rounded-pill border border-line bg-surface px-3 py-1 font-semibold text-brand hover:bg-surface-muted">{word("sections", s.key)}</a>
            </li>
          ))}
        </ul>
      </nav>
      {report.sections.map((section) => {
        const name = word("sections", section.key);
        return (
          <SectionCard key={section.key} id={`evidence-${section.key}`} title={name}
            actions={<span className="text-sm text-ink-muted">{t("evidence.clauses")}: <bdi dir="ltr">{section.clauses.join(", ")}</bdi></span>}>
            <div className="space-y-4" data-testid={`evidence-section-${section.key}`}>
              <dl className="grid gap-x-6 gap-y-3 sm:grid-cols-2 lg:grid-cols-4" aria-label={t("evidence.figuresOf", { section: name })}>
                {section.figures.map((f) => (
                  <div key={f.key}>
                    <dt className="text-sm text-ink-muted">{word("figures", f.key)}</dt>
                    <dd className="text-xl font-bold tabular-nums">{value(f)}</dd>
                  </div>
                ))}
              </dl>
              {section.samples === null ? <p className="text-sm text-ink-muted">{t("evidence.samplesHidden")}</p>
                : section.key === "audit" ? null
                  : section.samples.length === 0 ? <p className="text-sm text-ink-muted">{t("evidence.noSamples")}</p>
                    : (
                      <div className="overflow-x-auto" tabIndex={0} role="region" aria-label={`${name}: ${t("evidence.samples")}`}>
                        <table className={table}>
                          <caption className="sr-only">{name}: {t("evidence.samples")}</caption>
                          <thead>
                            <tr>
                              <th scope="col" className={cell}>{t("evidence.record")}</th>
                              <th scope="col" className={cell}>{t("evidence.state")}</th>
                              <th scope="col" className={cell}>{t("evidence.date")}</th>
                              <th scope="col" className={cell}>{t("evidence.decisions")}</th>
                            </tr>
                          </thead>
                          <tbody>
                            {section.samples.map((sample, i) => (
                              <tr key={`${sample.kind}-${sample.number ?? ""}-${i}`}>
                                <th scope="row" className={`${cell} min-w-48 font-normal`}>{record(sample)}</th>
                                <td className={cell}>{sample.people !== null ? t("evidence.people", { count: n(sample.people) }) : sample.state && <Badge>{word("states", sample.state)}</Badge>}</td>
                                <td className={`${cell} whitespace-nowrap`}>{sample.at && when(sample.at)}</td>
                                <td className={`${cell} min-w-56`}>{sample.approvals.length > 0 && <ul className="space-y-1">{sample.approvals.map(decision)}</ul>}</td>
                              </tr>
                            ))}
                          </tbody>
                        </table>
                      </div>
                    )}
            </div>
          </SectionCard>
        );
      })}
    </div>
  );
}
