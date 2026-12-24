"use client";

import { useId, useState, type FormEvent } from "react";
import { useLocale, useTranslations } from "next-intl";
import { Link, useRouter } from "@/i18n/navigation";
import type { CustomDomain } from "@/lib/branding";
import { postForFile, postJson } from "@/lib/client-api";
import { ofClient, type Client, type ClientAdministrator, type ClientTemplate } from "@/lib/clients";
import { textOf } from "@/lib/directory";
import { Badge } from "@/components/ui/Badge";
import { Button, buttonClass } from "@/components/ui/Button";
import { controlClass } from "@/components/ui/Button.classes";
import { SectionCard } from "@/components/ui/Card";
import { Dialog } from "@/components/ui/Dialog";
import { useConfirm } from "@/components/ui/useConfirm";
import { Outcome, useClientSave } from "./ClientForms";

const field = `block w-full ${controlClass}`;

/**
 * A client's own portal (task T2): its web address, its look, wording and privacy notice, and a
 * department template that makes its groups, SLA policies and catalog.
 */
export function ClientPortalCard({ client, domains, templates, permissions, csrfToken }: {
  client: Client;
  /** Null without `branding.manage`. */
  domains: CustomDomain[] | null;
  /** Null without `setup.manage`. */
  templates: ClientTemplate[] | null;
  permissions: readonly string[];
  csrfToken: string;
}) {
  const t = useTranslations("clients.portal");
  const locale = useLocale() as "en" | "ar";
  const id = useId();
  const router = useRouter();
  const confirm = useConfirm();
  const [host, setHost] = useState("");
  const [template, setTemplate] = useState(templates?.[0]?.key ?? "");
  const address = useClientSave();
  const department = useClientSave();
  const settings = [
    ["branding.manage", "branding"], ["notifications.manage", "notifications"], ["privacy.manage", "privacy"],
  ] as const;
  const open = settings.filter(([permission]) => permissions.includes(permission));

  async function addHost(event: FormEvent) {
    event.preventDefault();
    if (await address.run(() => postJson<CustomDomain>(`/v1/settings/branding/domains${ofClient(client.id)}`, { host: host.trim() }, csrfToken), t("hostAdded"))) {
      setHost("");
      router.refresh();
    }
  }
  async function apply() {
    const chosen = templates?.find((x) => x.key === template);
    if (!chosen) return;
    const name = textOf(client.name, locale);
    if (!(await confirm({ title: t("applyTitle", { template: textOf(chosen.name, locale), name }), description: t("applyHelp"), confirmLabel: t("apply"), danger: false }))) return;
    const both = (language: "en" | "ar") => [client.name[language] ?? client.name.en ?? client.name.ar, chosen.name[language] ?? chosen.name.en].filter(Boolean).join(language === "ar" ? "، " : ", ").slice(0, 150);
    if (await department.run(() => postJson(`/v1/setup/templates/${chosen.key}/apply${ofClient(client.id)}`, { departmentName: { en: both("en"), ar: both("ar") } }, csrfToken), t("applied"))) router.refresh();
  }

  return (
    <SectionCard title={t("title")}>
      <div className="space-y-5" data-testid="client-portal">
        {domains && (
          <form onSubmit={addHost} className="space-y-2">
            <h3 className="font-semibold">{t("host")}</h3>
            <p className="text-sm text-ink-muted" id={`${id}-host-help`}>{t("hostHelp")}</p>
            {domains.length > 0 && (
              <ul className="space-y-1">
                {domains.map((d) => (
                  <li key={d.id} className="flex flex-wrap items-center gap-2">
                    <span dir="ltr">{d.host}</span>
                    <Badge tone={d.status === "Verified" ? "ok" : "warn"} dot>{t(d.status === "Verified" ? "verified" : "pending")}</Badge>
                    {d.status !== "Verified" && <Link href="/settings/branding" className="text-brand underline">{t("records")}</Link>}
                  </li>
                ))}
              </ul>
            )}
            <div className="flex flex-wrap items-end gap-2">
              <div className="min-w-0 grow space-y-1">
                <label htmlFor={`${id}-host`} className="block text-sm font-semibold">{t("newHost")}</label>
                <input id={`${id}-host`} className={field} dir="ltr" maxLength={253} value={host} aria-describedby={`${id}-host-help`} onChange={(e) => setHost(e.target.value)} />
              </div>
              <Button type="submit" variant="secondary" disabled={address.busy || !host.trim()}>{t("addHost")}</Button>
            </div>
            <Outcome message={address.message} />
          </form>
        )}
        {open.length > 0 && (
          <div className="space-y-2">
            <h3 className="font-semibold">{t("own")}</h3>
            <p className="text-sm text-ink-muted">{t("ownHelp")}</p>
            <ul className="flex flex-wrap gap-2">
              {open.map(([, page]) => (
                <li key={page}><Link href={`/settings/${page}${ofClient(client.id)}`} className={buttonClass("secondary", "sm")}>{t(`pages.${page}`)}</Link></li>
              ))}
            </ul>
          </div>
        )}
        {templates && templates.length > 0 && (
          <div className="space-y-2">
            <h3 className="font-semibold">{t("template")}</h3>
            <p className="text-sm text-ink-muted">{t("templateHelp")}</p>
            <div className="flex flex-wrap items-end gap-2">
              <div className="space-y-1">
                <label htmlFor={`${id}-template`} className="block text-sm font-semibold">{t("templateChoice")}</label>
                <select id={`${id}-template`} className={`${controlClass} max-w-full`} value={template} onChange={(e) => setTemplate(e.target.value)}>
                  {templates.map((x) => <option key={x.key} value={x.key}>{textOf(x.name, locale)}</option>)}
                </select>
              </div>
              <Button variant="secondary" disabled={department.busy} onClick={() => void apply()}>{t("apply")}</Button>
            </div>
            <Outcome message={department.message} />
          </div>
        )}
      </div>
    </SectionCard>
  );
}

/** The client's administrator (task T2): a person by email, and the one-time link they set up their account with. */
export function ClientAdministratorForm({ client, csrfToken }: { client: Client; csrfToken: string }) {
  const t = useTranslations("clients.administrator");
  const locale = useLocale() as "en" | "ar";
  const id = useId();
  const router = useRouter();
  const [email, setEmail] = useState("");
  const [name, setName] = useState("");
  const [made, setMade] = useState<{ email: string; link: string } | null>(null);
  const [copied, setCopied] = useState(false);
  const { busy, message, run } = useClientSave();
  async function submit(event: FormEvent) {
    event.preventDefault();
    setMade(null);
    setCopied(false);
    const answer = await run(() => postJson<ClientAdministrator>(`/v1/clients/${client.id}/administrators`, { email: email.trim(), displayName: name.trim() || null }, csrfToken), null);
    if (answer) {
      // The token is only in the fragment, which browsers never send to a server.
      setMade({ email: answer.email, link: `${answer.host ? `https://${answer.host}` : window.location.origin}/${locale}/account-setup#${answer.token}` });
      setEmail("");
      setName("");
      router.refresh();
    }
  }
  return (
    <SectionCard title={t("title")}>
      <form onSubmit={submit} className="space-y-3" data-testid="client-administrator">
        <p className="text-sm text-ink-muted">{t("intro")}</p>
        <div className="grid gap-3 sm:grid-cols-2">
          <label className="space-y-1"><span className="block font-semibold">{t("email")}</span>
            <input type="email" required className={field} dir="ltr" autoComplete="off" value={email} onChange={(e) => setEmail(e.target.value)} /></label>
          <label className="space-y-1"><span className="block font-semibold">{t("name")}</span>
            <input className={field} dir="auto" autoComplete="off" maxLength={200} value={name} onChange={(e) => setName(e.target.value)} /></label>
        </div>
        <Outcome message={message} />
        {made && (
          <div role="status" className="space-y-2 rounded-control border border-line bg-surface-muted p-3" data-testid="administrator-link">
            <p>{t("made", { email: made.email })}</p>
            <label htmlFor={`${id}-link`} className="block text-sm font-semibold">{t("link")}</label>
            <input id={`${id}-link`} className={field} dir="ltr" readOnly value={made.link} onFocus={(e) => e.currentTarget.select()} />
            <Button variant="secondary" size="sm" onClick={() => void navigator.clipboard?.writeText(made.link).then(() => setCopied(true))}>{t(copied ? "copied" : "copy")}</Button>
          </div>
        )}
        <Button type="submit" disabled={busy || !email.trim() || !client.active}>{t("add")}</Button>
      </form>
    </SectionCard>
  );
}

/** When a client leaves (task T2): its data as a file, and erasing it once it is no longer served. */
export function ClientLeavingCard({ client, csrfToken }: { client: Client; csrfToken: string }) {
  const t = useTranslations("clients.leaving");
  const locale = useLocale() as "en" | "ar";
  const id = useId();
  const router = useRouter();
  const [asking, setAsking] = useState(false);
  const [key, setKey] = useState("");
  const file = useClientSave();
  const erasing = useClientSave();
  const name = textOf(client.name, locale);

  async function download() {
    const answer = await file.run(() => postForFile(`/v1/clients/${client.id}/export`, csrfToken), t("exported"));
    if (!answer) return;
    const url = URL.createObjectURL(answer.blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = answer.name ?? `${client.key}.zip`;
    link.click();
    window.setTimeout(() => URL.revokeObjectURL(url), 10_000);
  }
  async function erase(event: FormEvent) {
    event.preventDefault();
    if (await erasing.run(() => postJson(`/v1/clients/${client.id}/erase`, { key: key.trim() }, csrfToken), null)) {
      router.push("/clients");
      router.refresh();
    }
  }
  return (
    <SectionCard title={t("title")}>
      <div className="space-y-4" data-testid="client-leaving">
        <p className="text-sm text-ink-muted">{t("intro")}</p>
        <Button variant="secondary" disabled={file.busy} onClick={() => void download()}>{t(file.busy ? "exporting" : "export")}</Button>
        <Outcome message={file.message} />
        <p id={`${id}-erase`} className="text-sm text-ink-muted">{t(client.active ? "eraseActive" : "eraseHelp")}</p>
        <Button variant="danger" disabled={client.active} aria-describedby={`${id}-erase`} onClick={() => setAsking(true)}>{t("erase")}</Button>
      </div>
      <Dialog open={asking} onOpenChange={(o) => { if (!erasing.busy) { setAsking(o); setKey(""); } }} title={t("eraseTitle", { name })} description={t("eraseWarning")}>
        <form onSubmit={erase} className="space-y-3">
          <label htmlFor={`${id}-key`} className="block font-semibold">{t("typeKey", { key: client.key })}</label>
          <input id={`${id}-key`} className={field} dir="ltr" autoComplete="off" value={key} onChange={(e) => setKey(e.target.value)} />
          <Outcome message={erasing.message} />
          <div className="flex flex-wrap justify-end gap-2">
            <Button variant="secondary" disabled={erasing.busy} onClick={() => setAsking(false)}>{t("cancel")}</Button>
            <Button type="submit" variant="danger" disabled={erasing.busy || key.trim() !== client.key}>{t("eraseNow")}</Button>
          </div>
        </form>
      </Dialog>
    </SectionCard>
  );
}
