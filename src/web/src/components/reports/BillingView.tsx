import { getTranslations } from "next-intl/server";
import { formatDay, formatFigure, nameIn, type ReportDisplay, type SlaFigures } from "@/lib/reports";
import { formatDuration, type BillingReport, type TimeRow } from "@/lib/time";
import { BarList, KpiTile, type BarRow } from "./ReportCharts";

const cell = "border-b border-line px-3 py-(--space-row) text-start";
const num = "border-b border-line px-3 py-(--space-row) text-end tabular-nums";
const table = "w-full border-collapse text-start text-sm [&_thead_th]:bg-surface-muted [&_thead_th]:font-semibold [&_thead_th]:text-ink-muted [&_tbody_tr:hover]:bg-surface-muted";

/**
 * A client's service report of one month (task T3): tickets, time (billable and not), the contract's
 * hours used and the SLA results. Time and hours only, never prices. The client's own people see
 * no names of staff (the API leaves them out).
 */
export async function BillingView({ report, display }: { report: BillingReport; display: ReportDisplay }) {
  const [t, tTime] = await Promise.all([
    getTranslations({ locale: display.locale, namespace: "reports" }), getTranslations({ locale: display.locale, namespace: "time" }),
  ]);
  const n = (value: number) => formatFigure(value, display);
  const pct = (value: number | null) => (value === null ? t("labels.noData") : `${n(value)} %`);
  const length = (minutes: number) => formatDuration(minutes, tTime, display.locale, display.digits);
  const key = (group: "types" | "channels", value: string) => (t.has(`${group}.${value}`) ? t(`${group}.${value}`) : value);
  const priority = (value: string) => (value === "none" ? t("labels.none") : t("labels.priority", { value: n(Number(value)) }));
  const counts = (rows: { key: string; count: number }[], label: (key: string) => string): BarRow[] =>
    rows.map((r) => ({ key: r.key, label: label(r.key), value: { value: r.count, text: n(r.count) } }));
  const bars = (caption: string, rows: BarRow[]) =>
    <BarList caption={caption} rows={rows} labelHeading={t("labels.name")} valueHeading={t("labels.count")} empty={t("labels.empty")} />;
  const figures = (f: SlaFigures) => `${n(f.met)} / ${n(f.breached)}`;
  const { contract } = report;

  const time = (caption: string, rows: TimeRow[], testId: string) => (
    <div className="overflow-x-auto rounded-card border border-line bg-surface shadow-card" tabIndex={0} data-testid={testId}>
      {rows.length === 0 ? <div className="p-(--space-card)"><h3 className="font-semibold">{caption}</h3><p className="text-ink-muted">{t("billing.noTime")}</p></div> : (
        <table className={table}>
          <caption className="px-3 py-2 text-start font-semibold">{caption}</caption>
          <thead><tr>
            <th scope="col" className={cell}>{t("labels.name")}</th>
            <th scope="col" className={num}>{tTime("billable")}</th>
            <th scope="col" className={num}>{tTime("notBillable")}</th>
            <th scope="col" className={num}>{t("billing.total")}</th>
          </tr></thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.key}>
                <th scope="row" className={`${cell} font-normal`}><bdi>{nameIn(r.name, display.locale) || t("labels.none")}</bdi></th>
                <td className={num}>{length(r.time.billableMinutes)}</td>
                <td className={num}>{length(r.time.nonBillableMinutes)}</td>
                <td className={num}>{length(r.time.minutes)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  );

  return (
    <div className="space-y-(--space-gap)" data-testid="billing-report">
      <h2 className="text-xl font-bold"><bdi>{nameIn(report.clientName, display.locale)}</bdi></h2>
      <p className="text-sm">{t("period", { from: formatDay(report.from, display), to: formatDay(report.to, display) })}</p>
      <dl className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <KpiTile label={t("figures.created")} value={n(report.created)} note={t("billing.resolved", { count: n(report.resolved) })} testId="billing-created" />
        <KpiTile label={t("billing.billableTime")} value={length(report.time.billableMinutes)} note={t("billing.otherTime", { time: length(report.time.nonBillableMinutes) })} testId="billing-time" />
        <KpiTile label={t("figures.responseSla")} value={pct(report.response.percent)}
          note={t("labels.clocks", { met: n(report.response.met), breached: n(report.response.breached), running: n(report.response.running) })} />
        <KpiTile label={t("figures.resolutionSla")} value={pct(report.resolution.percent)}
          note={t("labels.clocks", { met: n(report.resolution.met), breached: n(report.resolution.breached), running: n(report.resolution.running) })} />
      </dl>
      <section aria-labelledby="billing-contract" className="space-y-2 rounded-card border border-line bg-surface p-(--space-card) shadow-card" data-testid="billing-contract">
        <h3 id="billing-contract" className="font-semibold">{t("billing.contract")}</h3>
        {!contract ? <p className="text-ink-muted">{t("billing.noContract")}</p> : (
          <>
            <p>{t("billing.used", { used: length(contract.usedMinutes), hours: n(contract.hoursPerMonth), percent: pct(contract.usedPercent) })}</p>
            {contract.overMinutes > 0 && <p className="font-semibold text-warn">{t("billing.over", { time: length(contract.overMinutes) })}</p>}
            {nameIn(contract.overageNote, display.locale) && <p className="whitespace-pre-wrap text-ink-muted" dir="auto">{nameIn(contract.overageNote, display.locale)}</p>}
          </>
        )}
      </section>
      <div className="grid gap-(--space-gap) lg:grid-cols-3">
        {bars(t("headings.byType"), counts(report.byType, (k) => key("types", k)))}
        {bars(t("headings.byPriority"), counts(report.byPriority, priority))}
        {bars(t("headings.byChannel"), counts(report.byChannel, (k) => key("channels", k)))}
      </div>
      {time(t("billing.byWorkType"), report.timeByWorkType, "billing-by-work-type")}
      {time(t("billing.byGroup"), report.timeByGroup, "billing-by-group")}
      {report.timeByPerson && time(t("billing.byPerson"), report.timeByPerson, "billing-by-person")}
      {report.slaByPriority.length > 0 && (
        <div className="overflow-x-auto rounded-card border border-line bg-surface shadow-card" tabIndex={0}>
          <table className={table}>
            <caption className="px-3 py-2 text-start font-semibold">{t("billing.slaByPriority")}</caption>
            <thead><tr>
              <th scope="col" className={cell}>{t("labels.name")}</th>
              <th scope="col" className={num}>{t("figures.responseSla")}</th>
              <th scope="col" className={num}>{t("labels.metBreached")}</th>
              <th scope="col" className={num}>{t("figures.resolutionSla")}</th>
              <th scope="col" className={num}>{t("labels.metBreached")}</th>
            </tr></thead>
            <tbody>
              {report.slaByPriority.map((r) => (
                <tr key={r.key}>
                  <th scope="row" className={`${cell} font-normal`}>{priority(r.key)}</th>
                  <td className={num}>{pct(r.response.percent)}</td><td className={num}>{figures(r.response)}</td>
                  <td className={num}>{pct(r.resolution.percent)}</td><td className={num}>{figures(r.resolution)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <p className="text-sm text-ink-muted">{t("billing.explained")}</p>
    </div>
  );
}
