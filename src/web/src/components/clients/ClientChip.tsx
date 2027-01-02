"use client";

import { Building2, Pencil } from "lucide-react";
import { useEffect, useId, useState, type FormEvent } from "react";
import { useLocale, useTranslations } from "next-intl";
import { ApiError, putJson } from "@/lib/client-api";
import { accessKinds, clientKinds, clientName, offeredKinds, type ClientAssignment, type ClientKind } from "@/lib/clients";
import { Button, buttonClass } from "@/components/ui/Button";
import { controlClass } from "@/components/ui/Button.classes";
import { Dialog } from "@/components/ui/Dialog";
import { useClients } from "./ClientsProvider";

/**
 * Whose a record is (task T1): the client's name on every record of an organisation that serves
 * clients, and nothing anywhere else. For people who manage that kind (sources, settings,
 * people, catalog...), a button that opens the choice of client.
 */
export function ClientChip({ kind, id, className = "" }: { kind: ClientKind; id: string; className?: string }) {
  const t = useTranslations("clients.chip");
  const locale = useLocale();
  const { clients, permissions, assignment, ask } = useClients();
  const [open, setOpen] = useState(false);
  useEffect(() => ask(kind, id), [ask, kind, id]);
  const value = assignment(kind, id);
  if (clients.length === 0 || !value) return null;

  const nameOf = (client: string) => {
    const found = clients.find((c) => c.id === client);
    return found ? clientName(found, locale) : t("another");
  };
  const manage = clientKinds[kind];
  const text = value.access !== null
    ? value.access === "Listed" ? (value.clientIds ?? []).map(nameOf).join(locale === "ar" ? "، " : ", ") : t(value.access === "All" ? "worksAll" : "own")
    : value.clientId ? nameOf(value.clientId)
      : value.offeredTo === null ? t("own")
        : value.offeredTo.length === 0 ? t("offeredAll") : t("offeredTo", { count: value.offeredTo.length });
  const label = (
    <>
      <Building2 aria-hidden="true" className="size-3 shrink-0" />
      <span className="sr-only">{t("label")} </span>
      <span dir="auto">{text}</span>
    </>
  );
  if (!manage || !permissions.includes(manage)) {
    return (
      <span className={`inline-flex max-w-full items-center gap-1 rounded-pill border border-line bg-surface-muted px-2 py-0.5 text-xs font-semibold text-ink ${className}`} data-testid="client-chip">
        {label}
      </span>
    );
  }
  return (
    <>
      <button type="button" onClick={() => setOpen(true)} aria-haspopup="dialog" data-testid="client-chip"
        className={`inline-flex min-h-[24px] max-w-full items-center gap-1 rounded-pill border border-line bg-surface-muted px-2 py-0.5 text-xs font-semibold text-ink hover:border-brand hover:text-brand ${className}`}>
        {label}
        <Pencil aria-hidden="true" className="size-3 shrink-0" />
        <span className="sr-only">{t("change")}</span>
      </button>
      {open && <AssignDialog kind={kind} value={value} onClose={() => setOpen(false)} />}
    </>
  );
}

type Offer = "none" | "all" | "some";

function AssignDialog({ kind, value, onClose }: { kind: ClientKind; value: ClientAssignment; onClose: () => void }) {
  const t = useTranslations("clients.assign");
  const locale = useLocale();
  const id = useId();
  const { clients, csrfToken, remember } = useClients();
  const byAccess = accessKinds.includes(kind);
  const canOffer = offeredKinds.includes(kind);
  const [clientId, setClientId] = useState(value.clientId ?? "");
  const [access, setAccess] = useState(value.access ?? "Own");
  const [offer, setOffer] = useState<Offer>(value.offeredTo === null ? "none" : value.offeredTo.length === 0 ? "all" : "some");
  const [chosen, setChosen] = useState<string[]>((byAccess ? value.clientIds : value.offeredTo) ?? []);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const picks = byAccess ? access === "Listed" : canOffer && clientId === "" && offer === "some";

  async function save(event: FormEvent) {
    event.preventDefault();
    if (picks && chosen.length === 0) {
      setError(t("chooseOne"));
      return;
    }
    setBusy(true);
    setError(null);
    try {
      const saved = await putJson<ClientAssignment>(`/v1/client-assignments/${kind}/${value.id}`, byAccess
        ? { access, clientIds: access === "Listed" ? chosen : [] }
        : { clientId: clientId || null, ...(canOffer && !clientId && offer !== "none" ? { offeredTo: offer === "all" ? [] : chosen } : {}) }, csrfToken ?? "");
      remember(kind, saved);
      onClose();
    } catch (problem) {
      const code = problem instanceof ApiError ? problem.code : null;
      setError(code && t.has(`errors.${code}`) ? t(`errors.${code}` as never) : t("failed"));
      setBusy(false);
    }
  }

  const list = picks && (
    <fieldset className="space-y-1">
      <legend className="font-semibold">{t("clients")}</legend>
      {clients.map((c) => (
        <label key={c.id} className="flex min-h-[24px] items-center gap-2">
          <input type="checkbox" className="size-5" checked={chosen.includes(c.id)}
            onChange={(e) => setChosen(e.target.checked ? [...chosen, c.id] : chosen.filter((x) => x !== c.id))} />
          <span dir="auto">{clientName(c, locale)}</span>
        </label>
      ))}
    </fieldset>
  );

  return (
    <Dialog open onOpenChange={(o) => { if (!o) onClose(); }} title={t("title")} description={t(byAccess ? "introAccess" : kind === "user" ? "introUser" : "intro")}>
      <form onSubmit={save} className="space-y-4" data-testid="client-assign">
        {byAccess ? (
          <div className="space-y-1">
            <label htmlFor={`${id}-access`} className="font-semibold">{t("access")}</label>
            <select id={`${id}-access`} className={`block w-full ${controlClass}`} value={access} onChange={(e) => setAccess(e.target.value as typeof access)}>
              {(["Own", "Listed", "All"] as const).map((a) => <option key={a} value={a}>{t(`accessModes.${a}`)}</option>)}
            </select>
          </div>
        ) : (
          <div className="space-y-1">
            <label htmlFor={`${id}-client`} className="font-semibold">{t("client")}</label>
            <select id={`${id}-client`} className={`block w-full ${controlClass}`} value={clientId} onChange={(e) => setClientId(e.target.value)}>
              <option value="">{t("own")}</option>
              {clients.map((c) => <option key={c.id} value={c.id}>{clientName(c, locale)}</option>)}
            </select>
          </div>
        )}
        {canOffer && clientId === "" && (
          <div className="space-y-1">
            <label htmlFor={`${id}-offer`} className="font-semibold">{t("offer")}</label>
            <select id={`${id}-offer`} className={`block w-full ${controlClass}`} value={offer} onChange={(e) => setOffer(e.target.value as Offer)}>
              {(["none", "all", "some"] as const).map((o) => <option key={o} value={o}>{t(`offers.${o}`)}</option>)}
            </select>
          </div>
        )}
        {list}
        <p role="alert" className="text-bad">{error}</p>
        <div className="flex flex-wrap justify-end gap-2">
          <button type="button" className={buttonClass("secondary")} onClick={onClose}>{t("cancel")}</button>
          <Button type="submit" disabled={busy}>{t("save")}</Button>
        </div>
      </form>
    </Dialog>
  );
}
