"use client";

import { useId, useState, type FormEvent } from "react";
import { useTranslations } from "next-intl";
import { BilingualInputs } from "@/components/directory/common";
import { Button } from "@/components/ui/Button";
import { controlClass } from "@/components/ui/Button.classes";
import { SectionCard } from "@/components/ui/Card";
import { useConfirm } from "@/components/ui/useConfirm";
import { useRouter } from "@/i18n/navigation";
import { deleteRequest, putJson } from "@/lib/client-api";
import type { DigitSystem } from "@/lib/format";
import { formatFigure, nameIn } from "@/lib/reports";
import { monthName, type ClientContract } from "@/lib/time";
import { Outcome, useClientSave } from "./ClientForms";

const cell = "border-b border-line px-3 py-(--space-row) text-start align-top";

/**
 * The hours a month a client's contract covers (task T3; optional). A row holds from its month on,
 * until the next; reports of earlier months stay as they were. Hours only, never prices.
 */
export function ClientContractCard({ clientId, contracts, canChange, months, display, csrfToken }: {
  clientId: string;
  contracts: ClientContract[];
  canChange: boolean;
  /** Months to choose from (yyyy-MM), the latest first. */
  months: string[];
  display: { locale: string; digits: DigitSystem };
  csrfToken: string;
}) {
  const t = useTranslations("clients.contract");
  const id = useId();
  const router = useRouter();
  const confirm = useConfirm();
  const { busy, message, run } = useClientSave();
  // The current month: a year of later ones comes before it.
  const [month, setMonth] = useState(months[12] ?? months[0]!);
  const [ends, setEnds] = useState(false);
  const [hours, setHours] = useState(contracts[0]?.hoursPerMonth ? String(contracts[0].hoursPerMonth) : "");
  const [note, setNote] = useState({ en: contracts[0]?.overageNote.en ?? "", ar: contracts[0]?.overageNote.ar ?? "" });
  const [problem, setProblem] = useState(false);
  const name = (m: string) => monthName(m, display.locale, display.digits);
  const figures = { ...display, calendar: "gregory" as const };

  async function submit(event: FormEvent) {
    event.preventDefault();
    const value = Number(hours);
    if (!ends && (hours.trim() === "" || !Number.isFinite(value) || value < 0 || value > 100_000)) {
      setProblem(true);
      return;
    }
    setProblem(false);
    const saved = await run(() => putJson<ClientContract[]>(`/v1/clients/${clientId}/contracts/${month}`,
      { hoursPerMonth: ends ? null : value, overageNote: { en: note.en.trim() || null, ar: note.ar.trim() || null } }, csrfToken), t("saved"));
    if (saved) router.refresh();
  }
  async function remove(row: ClientContract) {
    if (!(await confirm({ title: t("removeTitle", { month: name(row.month) }), description: t("removeHelp"), confirmLabel: t("remove") }))) return;
    if (await run(async () => { await deleteRequest(`/v1/clients/${clientId}/contracts/${row.month}`, csrfToken); return true; }, t("removed"))) router.refresh();
  }

  return (
    <SectionCard title={t("title")}>
      <div className="space-y-4" data-testid="client-contract">
        <p className="text-sm text-ink-muted">{t("intro")}</p>
        {contracts.length === 0 ? <p className="text-ink-muted">{t("none")}</p> : (
          <div className="overflow-x-auto" tabIndex={0}>
            <table className="w-full border-collapse text-sm [&_thead_th]:bg-surface-muted [&_thead_th]:font-semibold [&_thead_th]:text-ink-muted">
              <caption className="sr-only">{t("title")}</caption>
              <thead><tr>
                <th scope="col" className={cell}>{t("from")}</th>
                <th scope="col" className={cell}>{t("hours")}</th>
                <th scope="col" className={cell}>{t("note")}</th>
                {canChange && <th scope="col" className={cell}><span className="sr-only">{t("remove")}</span></th>}
              </tr></thead>
              <tbody>
                {contracts.map((row) => (
                  <tr key={row.month} data-testid="contract-row">
                    <th scope="row" className={`${cell} whitespace-nowrap font-normal`}>{name(row.month)}</th>
                    <td className={cell}>{row.hoursPerMonth === null ? t("ended") : t("hoursValue", { hours: formatFigure(row.hoursPerMonth, figures) })}</td>
                    <td className={cell}><span className="whitespace-pre-wrap" dir="auto">{nameIn(row.overageNote, display.locale) || "—"}</span></td>
                    {canChange && <td className={`${cell} text-end`}><Button variant="danger" size="sm" disabled={busy} aria-label={t("removeRow", { month: name(row.month) })} onClick={() => void remove(row)}>{t("remove")}</Button></td>}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {canChange && (
          <form onSubmit={submit} className="max-w-3xl space-y-3" noValidate aria-label={t("set")}>
            <h3 className="font-semibold">{t("set")}</h3>
            <div className="grid gap-3 sm:grid-cols-2">
              <div className="space-y-1">
                <label htmlFor={`${id}-month`} className="block font-semibold">{t("from")}</label>
                <select id={`${id}-month`} className={controlClass} value={month} onChange={(e) => setMonth(e.target.value)}>
                  {months.map((m) => <option key={m} value={m}>{name(m)}</option>)}
                </select>
              </div>
              <div className="space-y-1">
                <label htmlFor={`${id}-hours`} className="block font-semibold">{t("hours")}</label>
                <input id={`${id}-hours`} type="number" inputMode="decimal" min={0} max={100000} step="0.25" className={controlClass} disabled={ends} value={ends ? "" : hours}
                  aria-invalid={problem || undefined} aria-describedby={problem ? `${id}-problem` : undefined} onChange={(e) => setHours(e.target.value)} />
                {problem && <p id={`${id}-problem`} role="alert" className="text-sm font-semibold text-bad">{t("hoursInvalid")}</p>}
              </div>
            </div>
            <label className="flex min-h-[24px] items-center gap-2">
              <input type="checkbox" className="size-[20px]" checked={ends} onChange={(e) => { setEnds(e.target.checked); setProblem(false); }} />{t("ends")}
            </label>
            <BilingualInputs id={`${id}-note`} label={t("noteLabel")} en={note.en} ar={note.ar} maxLength={500} onChange={setNote} />
            <Button type="submit" disabled={busy}>{t("save")}</Button>
          </form>
        )}
        <Outcome message={message} />
      </div>
    </SectionCard>
  );
}
