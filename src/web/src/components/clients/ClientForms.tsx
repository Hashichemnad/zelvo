"use client";

import { useId, useState, type FormEvent } from "react";
import { useLocale, useTranslations } from "next-intl";
import { useRouter } from "@/i18n/navigation";
import { ApiError, deleteRequest, getJson, patchJson, postJson, putJson } from "@/lib/client-api";
import type { Client, ClientDetail, ClientMode } from "@/lib/clients";
import { textOf, type GroupSummary, type UserPage } from "@/lib/directory";
import { Localized } from "@/components/directory/common";
import { Button, buttonClass } from "@/components/ui/Button";
import { controlClass } from "@/components/ui/Button.classes";
import { SectionCard } from "@/components/ui/Card";
import { SaveBar } from "@/components/ui/SaveBar";
import { ProblemsSummary, problemsFrom, type Problem } from "@/components/ui/ProblemsSummary";
import { useConfirm } from "@/components/ui/useConfirm";

type Text = { en: string; ar: string };
const toName = (name: Text) => ({ en: name.en.trim() || null, ar: name.ar.trim() || null });
const toDomains = (text: string) => text.split(/[\s,،]+/).map((d) => d.trim()).filter(Boolean);
const field = `block w-full ${controlClass}`;

/** One change at a time and how it went, in the clients' own words. */
export function useClientSave() {
  const t = useTranslations("clients.errors");
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ ok: boolean; text: string; problems?: Problem[] } | null>(null);
  async function run<T>(action: () => Promise<T>, done: string | null): Promise<T | undefined> {
    setBusy(true);
    setMessage(null);
    try {
      const result = await action();
      setMessage(done ? { ok: true, text: done } : null);
      return result;
    } catch (error) {
      const code = error instanceof ApiError ? error.code : null;
      setMessage({ ok: false, text: code && t.has(code) ? t(code as never) : t("failed"), problems: problemsFrom(error) });
      return undefined;
    } finally {
      setBusy(false);
    }
  }
  return { busy, message, run };
}

export function Outcome({ message }: { message: { ok: boolean; text: string; problems?: Problem[] } | null }) {
  return (
    <>
      {message && !message.ok && message.problems && message.problems.length > 0 && <ProblemsSummary problems={message.problems} />}
      <p role="status" aria-live="polite" className={message?.ok ? "text-ok" : "text-bad"}>{message?.text}</p>
    </>
  );
}

/** Settings → Client mode (task T1): off by default; it stays on while there are clients. */
export function ClientModeForm({ initial, csrfToken }: { initial: ClientMode; csrfToken: string }) {
  const t = useTranslations("clients.mode");
  const id = useId();
  const router = useRouter();
  const [saved, setSaved] = useState(initial);
  const [enabled, setEnabled] = useState(initial.enabled);
  const { busy, message, run } = useClientSave();
  async function submit(event: FormEvent) {
    event.preventDefault();
    const next = await run(() => putJson<ClientMode>("/v1/settings/client-mode", { enabled }, csrfToken), t("saved"));
    if (next) {
      setSaved(next);
      router.refresh();
    }
  }
  return (
    <form onSubmit={submit} className="max-w-2xl space-y-4" data-testid="client-mode">
      <label className="flex items-start gap-2">
        <input type="checkbox" className="mt-1 size-5" checked={enabled} disabled={saved.enabled && saved.clients > 0} aria-describedby={`${id}-help`}
          onChange={(e) => setEnabled(e.target.checked)} />
        <span>
          <span className="font-semibold">{t("enabled")}</span>
          <span id={`${id}-help`} className="block text-sm text-ink-muted">{t(saved.clients > 0 ? "inUse" : "enabledHelp")}</span>
        </span>
      </label>
      <p data-testid="client-limit">{t("count", { active: saved.activeClients, max: saved.maxClients })}</p>
      <SaveBar dirty={enabled !== saved.enabled} busy={busy} onDiscard={() => setEnabled(saved.enabled)} status={message?.text ?? null} statusTone={message?.ok ? "ok" : "bad"} />
    </form>
  );
}

function ClientFields({ id, name, onName, domains, onDomains }: { id: string; name: Text; onName: (name: Text) => void; domains: string; onDomains: (domains: string) => void }) {
  const t = useTranslations("clients.form");
  return (
    <>
      <div className="grid gap-3 sm:grid-cols-2">
        <label className="space-y-1"><span className="block font-semibold">{t("nameEn")}</span>
          <input className={field} lang="en" dir="ltr" maxLength={200} value={name.en} onChange={(e) => onName({ ...name, en: e.target.value })} /></label>
        <label className="space-y-1"><span className="block font-semibold">{t("nameAr")}</span>
          <input className={field} lang="ar" dir="rtl" maxLength={200} value={name.ar} onChange={(e) => onName({ ...name, ar: e.target.value })} /></label>
      </div>
      <div className="space-y-1">
        <label htmlFor={`${id}-domains`} className="block font-semibold">{t("domains")}</label>
        <input id={`${id}-domains`} className={field} dir="ltr" value={domains} aria-describedby={`${id}-domains-help`} onChange={(e) => onDomains(e.target.value)} />
        <p id={`${id}-domains-help`} className="text-sm text-ink-muted">{t("domainsHelp")}</p>
      </div>
    </>
  );
}

/** Adds a client (task T1). */
export function NewClientForm({ csrfToken }: { csrfToken: string }) {
  const t = useTranslations("clients.form");
  const id = useId();
  const router = useRouter();
  const [key, setKey] = useState("");
  const [name, setName] = useState<Text>({ en: "", ar: "" });
  const [domains, setDomains] = useState("");
  const { busy, message, run } = useClientSave();
  async function submit(event: FormEvent) {
    event.preventDefault();
    const created = await run(() => postJson<Client>("/v1/clients", { key: key.trim(), name: toName(name), emailDomains: toDomains(domains) }, csrfToken), null);
    if (created) {
      router.push(`/clients/${created.id}`);
      router.refresh();
    }
  }
  return (
    <form onSubmit={submit} className="max-w-3xl space-y-4 rounded-card border border-line bg-surface p-(--space-card) shadow-card" data-testid="new-client">
      <ClientFields id={id} name={name} onName={setName} domains={domains} onDomains={setDomains} />
      <div className="space-y-1">
        <label htmlFor={`${id}-key`} className="block font-semibold">{t("key")}</label>
        <input id={`${id}-key`} required className={field} dir="ltr" maxLength={40} pattern="[a-z0-9]([a-z0-9\-]*[a-z0-9])?" value={key} aria-describedby={`${id}-key-help`}
          onChange={(e) => setKey(e.target.value)} />
        <p id={`${id}-key-help`} className="text-sm text-ink-muted">{t("keyHelp")}</p>
      </div>
      <Outcome message={message} />
      <Button type="submit" disabled={busy || (!name.en.trim() && !name.ar.trim())}>{t("add")}</Button>
    </form>
  );
}

/** A client's name, domains and whether it is served, and deleting one without records. */
export function ClientDetailsForm({ client, csrfToken }: { client: Client; csrfToken: string }) {
  const t = useTranslations("clients.form");
  const locale = useLocale() as "en" | "ar";
  const id = useId();
  const router = useRouter();
  const confirm = useConfirm();
  const [name, setName] = useState<Text>({ en: client.name.en ?? "", ar: client.name.ar ?? "" });
  const [domains, setDomains] = useState(client.emailDomains.join(", "));
  const [active, setActive] = useState(client.active);
  const { busy, message, run } = useClientSave();
  async function submit(event: FormEvent) {
    event.preventDefault();
    if (client.active && !active && !(await confirm({ title: t("deactivate", { name: textOf(client.name, locale) }), description: t("deactivateHelp"), confirmLabel: t("deactivateShort") }))) return;
    if (await run(() => patchJson<Client>(`/v1/clients/${client.id}`, { name: toName(name), emailDomains: toDomains(domains), active }, csrfToken), t("saved"))) router.refresh();
  }
  async function remove() {
    if (!(await confirm({ title: t("delete", { name: textOf(client.name, locale) }), description: t("deleteHelp") }))) return;
    if ((await run(async () => { await deleteRequest(`/v1/clients/${client.id}`, csrfToken); return true; }, null)) === true) {
      router.push("/clients");
      router.refresh();
    }
  }
  return (
    <SectionCard title={t("details")}>
      <form onSubmit={submit} className="space-y-4" data-testid="client-details">
        <ClientFields id={id} name={name} onName={setName} domains={domains} onDomains={setDomains} />
        <label className="flex items-start gap-2">
          <input type="checkbox" className="mt-1 size-5" checked={active} aria-describedby={`${id}-active`} onChange={(e) => setActive(e.target.checked)} />
          <span>
            <span className="font-semibold">{t("active")}</span>
            <span id={`${id}-active`} className="block text-sm text-ink-muted">{t("activeHelp")}</span>
          </span>
        </label>
        <Outcome message={message} />
        <div className="flex flex-wrap gap-2">
          <Button type="submit" disabled={busy || (!name.en.trim() && !name.ar.trim())}>{t("save")}</Button>
          <Button variant="danger" disabled={busy} onClick={() => void remove()}>{t("deleteShort")}</Button>
        </div>
      </form>
    </SectionCard>
  );
}

/** Who serves a client: groups, which also get its tickets, and people by name. Administrators serve every client. */
export function ClientAccessForm({ detail, groups, csrfToken, headingLevel }: { detail: ClientDetail; groups: GroupSummary[]; csrfToken: string; headingLevel?: "client" }) {
  const t = useTranslations("clients.access");
  const locale = useLocale() as "en" | "ar";
  const id = useId();
  const router = useRouter();
  const [groupIds, setGroupIds] = useState(detail.groups.map((g) => g.id));
  const [people, setPeople] = useState(detail.users);
  const [query, setQuery] = useState("");
  const [found, setFound] = useState<{ id: string; displayName: string | null }[] | null>(null);
  const { busy, message, run } = useClientSave();
  const name = textOf(detail.client.name, locale);

  async function save(event: FormEvent) {
    event.preventDefault();
    const next = await run(() => putJson<ClientDetail>(`/v1/clients/${detail.client.id}/access`, { userIds: people.map((p) => p.id), groupIds }, csrfToken), t("saved"));
    if (next) router.refresh();
  }
  async function find() {
    const page = await run(() => getJson<UserPage>(`/v1/users?${new URLSearchParams({ q: query.trim(), status: "Active", pageSize: "20", client: "own" })}`), null);
    if (page) setFound(page.items.filter((u) => !people.some((p) => p.id === u.id)).map((u) => ({ id: u.id, displayName: u.displayName ?? u.email ?? null })));
  }
  const shown = groups.filter((g) => g.active || groupIds.includes(g.id));

  return (
    <SectionCard title={headingLevel === "client" ? name : t("title")}>
      <form onSubmit={save} className="space-y-4" aria-label={t("formLabel", { name })} data-testid="client-access">
        <fieldset className="space-y-1">
          <legend className="font-semibold">{t("groups")}</legend>
          <p className="text-sm text-ink-muted">{t("groupsHelp")}</p>
          {shown.length === 0 && <p>{t("noGroups")}</p>}
          <div className="grid gap-1 sm:grid-cols-2">
            {shown.map((g) => (
              <label key={g.id} className="flex min-h-[24px] items-center gap-2">
                <input type="checkbox" className="size-5" checked={groupIds.includes(g.id)}
                  onChange={(e) => setGroupIds(e.target.checked ? [...groupIds, g.id] : groupIds.filter((x) => x !== g.id))} />
                <Localized text={g.name} locale={locale} />
              </label>
            ))}
          </div>
        </fieldset>
        <fieldset className="space-y-2">
          <legend className="font-semibold">{t("people")}</legend>
          <p className="text-sm text-ink-muted">{t("peopleHelp")}</p>
          <ul className="space-y-1">
            {people.map((p) => (
              <li key={p.id} className="flex flex-wrap items-center gap-2">
                <span dir="auto">{p.displayName ?? "—"}</span>
                <button type="button" className={buttonClass("secondary", "sm")} onClick={() => setPeople(people.filter((x) => x.id !== p.id))}>
                  {t("remove", { name: p.displayName ?? "—" })}
                </button>
              </li>
            ))}
          </ul>
          <div className="flex flex-wrap items-end gap-2">
            <div className="space-y-1">
              <label htmlFor={`${id}-q`} className="block text-sm font-semibold">{t("find")}</label>
              <input id={`${id}-q`} type="search" dir="auto" className={controlClass} value={query} onChange={(e) => setQuery(e.target.value)}
                onKeyDown={(e) => { if (e.key === "Enter") { e.preventDefault(); void find(); } }} />
            </div>
            <Button variant="secondary" disabled={busy || !query.trim()} onClick={() => void find()}>{t("findShort")}</Button>
          </div>
          {found && (found.length === 0 ? <p role="status">{t("nobody")}</p> : (
            <ul className="flex flex-wrap gap-2">
              {found.map((u) => (
                <li key={u.id}>
                  <button type="button" className={buttonClass("secondary", "sm")} onClick={() => { setPeople([...people, u]); setFound(found.filter((x) => x.id !== u.id)); }}>
                    {t("add", { name: u.displayName ?? "—" })}
                  </button>
                </li>
              ))}
            </ul>
          ))}
        </fieldset>
        <Outcome message={message} />
        <Button type="submit" disabled={busy}>{t("save")}</Button>
      </form>
    </SectionCard>
  );
}
