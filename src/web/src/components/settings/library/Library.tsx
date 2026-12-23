"use client";

import { useId, useRef, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { primaryButton, SaveStatusLine, smallButton, useSaver } from "@/components/directory/common";
import { fieldInput } from "@/components/forms/ui";
import { Link, useRouter } from "@/i18n/navigation";
import { ApiError, deleteRequest, postFile, postJson, putJson } from "@/lib/client-api";
import { textOf, type LibraryInstall, type LibraryPreview, type LibraryProblem, type LibraryState } from "@/lib/library";
import { useConfirm } from "@/components/ui/useConfirm";

/** Problems the API listed for a refused package. */
function Problems({ problems }: { problems: LibraryProblem[] }) {
  const t = useTranslations("library");
  if (problems.length === 0) return null;
  return (
    <div role="alert" className="space-y-1 rounded-control border border-bad p-3">
      <p className="font-semibold">{t("problemsHeading")}</p>
      <ul className="list-disc space-y-1 ps-5 text-sm">
        {problems.map((p, i) => <li key={i}><span className="font-mono" dir="ltr">{p.path}</span>: <span dir="auto">{p.message}</span></li>)}
      </ul>
    </div>
  );
}

/** Upload a .connector file or import one from the updates inbox; a checked package opens its preview. */
export function LibraryImport({ state, csrfToken }: { state: LibraryState; csrfToken: string }) {
  const t = useTranslations("library");
  const router = useRouter();
  const id = useId();
  const input = useRef<HTMLInputElement>(null);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  const [problems, setProblems] = useState<LibraryProblem[]>([]);
  const refused = (error: unknown) => {
    const code = error instanceof ApiError ? error.code : null;
    setMessage(code && t.has(`refusals.${code}`) ? t(`refusals.${code}`) : t("refusals.other"));
    setProblems(error instanceof ApiError && Array.isArray(error.details.problems) ? (error.details.problems as LibraryProblem[]) : []);
  };
  const go = async (run: () => Promise<LibraryPreview>) => {
    setBusy(true);
    setMessage(null);
    setProblems([]);
    try {
      const preview = await run();
      router.push(`/settings/integrations/library/imports/${preview.package.id}`);
    } catch (error) {
      refused(error);
    } finally {
      setBusy(false);
    }
  };
  return (
    <section aria-labelledby={`${id}-heading`} className="space-y-3 rounded-card border border-line p-4">
      <h2 id={`${id}-heading`} className="text-xl font-bold">{t("importHeading")}</h2>
      <p className="text-sm text-ink-muted">{t("importHelp")}</p>
      <div className="flex flex-wrap items-end gap-3">
        <label className="block space-y-1">
          <span className="block font-semibold">{t("file")}</span>
          <input ref={input} type="file" accept=".connector" className={fieldInput} data-testid="library-file" />
        </label>
        <button type="button" className={primaryButton} disabled={busy} onClick={() => {
          const file = input.current?.files?.[0];
          if (file) void go(() => postFile<LibraryPreview>("/v1/library/imports", file, csrfToken));
        }}>{t("upload")}</button>
      </div>
      {state.inbox.length > 0 && (
        <div className="space-y-1">
          <p className="font-semibold">{t("inbox")}</p>
          <ul className="space-y-1">
            {state.inbox.map((f) => (
              <li key={f.fileName} className="flex flex-wrap items-center gap-2">
                <span className="font-mono" dir="ltr">{f.fileName}</span>
                <button type="button" className={smallButton} disabled={busy}
                  onClick={() => void go(() => postJson<LibraryPreview>(`/v1/library/inbox/${encodeURIComponent(f.fileName)}/import`, {}, csrfToken))}>
                  {t("importFile", { name: f.fileName })}
                </button>
              </li>
            ))}
          </ul>
        </div>
      )}
      {message && <p role="status">{message}</p>}
      <Problems problems={problems} />
    </section>
  );
}

/** The preview's decision: keep or replace for what exists, then approve or discard (integrations.manage). */
export function LibraryApproval({ preview, csrfToken }: { preview: LibraryPreview; csrfToken: string }) {
  const t = useTranslations("library");
  const locale = useLocale() as "en" | "ar";
  const router = useRouter();
  const id = useId();
  const { status, run, busy } = useSaver();
  const existing = preview.items.filter((i) => i.exists);
  const [choices, setChoices] = useState<Record<string, "keep" | "replace">>(Object.fromEntries(existing.map((i) => [i.choice, "replace" as const])));
  return (
    <section aria-labelledby={`${id}-heading`} className="space-y-3 rounded-card border border-line p-4">
      <h2 id={`${id}-heading`} className="text-xl font-bold">{t("decision")}</h2>
      {existing.length > 0 && (
        <fieldset className="space-y-2">
          <legend className="font-semibold">{t("existingHeading")}</legend>
          {existing.map((i) => (
            <div key={i.choice} role="radiogroup" aria-label={`${t(`kinds.${i.kind}`)} ${textOf(i.name, locale) || i.key}`} className="flex flex-wrap items-center gap-3">
              <span className="min-w-0 break-words" dir="auto">{t(`kinds.${i.kind}`)}: {textOf(i.name, locale) || i.key}</span>
              {(["replace", "keep"] as const).map((c) => (
                <label key={c} className="inline-flex items-center gap-1">
                  <input type="radio" name={`${id}-${i.choice}`} checked={choices[i.choice] === c} onChange={() => setChoices({ ...choices, [i.choice]: c })} />
                  {t(`choices.${c}`)}
                </label>
              ))}
            </div>
          ))}
        </fieldset>
      )}
      <div className="flex flex-wrap gap-2">
        <button type="button" className={primaryButton} disabled={busy || preview.problems.length > 0} data-testid="approve-package" onClick={async () => {
          const installed = await run(() => postJson<LibraryInstall>(`/v1/library/imports/${preview.package.id}/approve`, { choices }, csrfToken));
          if (installed) router.push(`/settings/integrations/library/${installed.key}`);
        }}>{t("approve")}</button>
        <button type="button" className={smallButton} disabled={busy} onClick={async () => {
          if (await run(async () => { await postJson(`/v1/library/imports/${preview.package.id}/discard`, {}, csrfToken); return true; })) {
            router.push("/settings/integrations/library");
          }
        }}>{t("discard")}</button>
      </div>
      <p className="text-sm text-ink-muted">{t("approveHelp")}</p>
      <SaveStatusLine status={status} />
    </section>
  );
}

/** An installed package's settings and secrets, then switched on; new webhook tokens are shown once. */
export function LibraryConfiguration({ install, csrfToken }: { install: LibraryInstall; csrfToken: string }) {
  const t = useTranslations("library");
  const locale = useLocale() as "en" | "ar";
  const router = useRouter();
  const id = useId();
  const { status, run, busy } = useSaver();
  const [settings, setSettings] = useState<Record<string, string>>(Object.fromEntries(install.declaration.settings.map((s) => [s.key, install.settings[s.key] ?? ""])));
  const [secrets, setSecrets] = useState<Record<string, string>>({});
  const [tokens, setTokens] = useState<Record<string, string>>({});
  const [errors, setErrors] = useState<Record<string, string[]>>({});
  return (
    <form className="space-y-4 rounded-card border border-line p-4" aria-labelledby={`${id}-heading`} onSubmit={async (e) => {
      e.preventDefault();
      setErrors({});
      const body = { settings, secrets: Object.fromEntries(Object.entries(secrets).filter(([, v]) => v.length > 0)) };
      const saved = await run(async () => {
        try {
          return await putJson<{ install: LibraryInstall; tokens: Record<string, string> }>(`/v1/library/installs/${install.key}/configuration`, body, csrfToken);
        } catch (error) {
          if (error instanceof ApiError && error.details.errors && typeof error.details.errors === "object") setErrors(error.details.errors as Record<string, string[]>);
          throw error;
        }
      });
      if (saved) {
        setTokens(saved.tokens);
        setSecrets({});
        router.refresh();
      }
    }}>
      <h2 id={`${id}-heading`} className="text-xl font-bold">{t("configureHeading")}</h2>
      <p className="text-sm text-ink-muted">{t(install.declaration.settings.some((s) => s.ownHost) ? "configureHelpOwn" : "configureHelp", { hosts: install.declaration.hosts.join(", ") || "—" })}</p>
      {install.declaration.settings.map((s) => (
        <div key={s.key} className="space-y-1">
          <label className="block space-y-1">
            <span className="block font-semibold">{textOf(s.name, locale) || s.key}{s.required ? ` ${t("required")}` : ""}</span>
            <input value={settings[s.key] ?? ""} onChange={(e) => setSettings({ ...settings, [s.key]: e.target.value })} dir="ltr" className={fieldInput}
              required={s.required} aria-invalid={errors[`settings.${s.key}`] ? true : undefined} aria-describedby={`${id}-${s.key}-help`} />
          </label>
          <p id={`${id}-${s.key}-help`} className="text-sm text-ink-muted">{errors[`settings.${s.key}`]?.join(" ") ?? textOf(s.description, locale)}</p>
        </div>
      ))}
      {install.declaration.secrets.map((s) => (
        <div key={s.key} className="space-y-1">
          <label className="block space-y-1">
            <span className="block font-semibold">{textOf(s.name, locale) || s.key}</span>
            <input type="password" autoComplete="off" value={secrets[s.key] ?? ""} onChange={(e) => setSecrets({ ...secrets, [s.key]: e.target.value })} dir="ltr" className={fieldInput}
              aria-describedby={`${id}-${s.key}-secret-help`} aria-invalid={errors[`secrets.${s.key}`] ? true : undefined} />
          </label>
          <p id={`${id}-${s.key}-secret-help`} className="text-sm text-ink-muted">
            {errors[`secrets.${s.key}`]?.join(" ") ?? (install.secretsSet.includes(s.key) ? t("secretSet") : textOf(s.description, locale))}
          </p>
        </div>
      ))}
      <button type="submit" className={primaryButton} disabled={busy} data-testid="configure-package">{t("configure")}</button>
      <SaveStatusLine status={status} />
      {Object.keys(tokens).length > 0 && (
        <div role="status" className="space-y-1 rounded-control border border-warn p-3">
          <p className="font-semibold">{t("tokensHeading")}</p>
          {Object.entries(tokens).map(([key, token]) => <p key={key}><span className="font-semibold">{key}</span>: <code className="break-all" dir="ltr">{token}</code></p>)}
          <p className="text-sm">{t("tokensHelp")}</p>
        </div>
      )}
    </form>
  );
}

/** Remove an installed package: switched off, its data kept. */
export function RemovePackageButton({ packageKey, csrfToken }: { packageKey: string; csrfToken: string }) {
  const confirm = useConfirm();
  const t = useTranslations("library");
  const router = useRouter();
  const { status, run, busy } = useSaver();
  const [sure, setSure] = useState(false);
  return (
    <div className="space-y-2">
      <label className="inline-flex items-start gap-2">
        <input type="checkbox" className="mt-1" checked={sure} onChange={(e) => setSure(e.target.checked)} />
        <span>{t("removeConfirm")}</span>
      </label>
      <button type="button" className={smallButton} disabled={busy || !sure} onClick={async () => { if (await confirm({ title: t("remove") })) (async () => {
        if (await run(async () => { await deleteRequest(`/v1/library/installs/${packageKey}`, csrfToken); return true; })) router.refresh();
      })(); }}>{t("remove")}</button>
      <SaveStatusLine status={status} />
    </div>
  );
}

/** A link to an installed package. */
export function PackageLink({ packageKey, children }: { packageKey: string; children: React.ReactNode }) {
  return <Link href={`/settings/integrations/library/${packageKey}`} className="font-semibold text-brand underline-offset-4 hover:underline">{children}</Link>;
}
