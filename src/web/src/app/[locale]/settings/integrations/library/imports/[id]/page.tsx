import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { LibraryApproval } from "@/components/settings/library/Library";
import { DeclarationView } from "@/components/settings/library/DeclarationView";
import { PackageRunbooks } from "@/components/settings/library/PackageRunbooks";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { textOf, type LibraryPreview } from "@/lib/library";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/integrations/library/imports/[id]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "library" });
  return { title: t("previewTitle") };
}

/**
 * A connector package before approval (task X3): its declaration of what it reads and writes,
 * what an upgrade asks for that the installed version did not, its connectors and their
 * operations (the workflow actions it offers), its scripts with their access, what it makes and
 * what exists (keep or replace), its runbooks (task R3, installed as drafts), and its problems.
 */
export default async function LibraryPreviewPage({ params }: PageProps<"/[locale]/settings/integrations/library/imports/[id]">) {
  const { locale, id } = await params;
  if (!/^[0-9a-f-]{36}$/i.test(id)) notFound();
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/integrations/library/imports/${id}`);
  const t = await getTranslations({ locale, namespace: "library" });
  if (!(user?.permissions ?? []).includes("integrations.manage")) return <p role="alert">{t("unavailable")}</p>;
  const preview = await getJsonAs<LibraryPreview>(`/api/v1/library/imports/${id}`, session.data.accessToken, tenant);
  if (!preview) notFound();
  const lang = locale as "en" | "ar";
  return (
    <article aria-labelledby="preview-heading" className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <h2 id="preview-heading" className="text-xl font-bold" dir="auto">{textOf(preview.package.name, lang)} <span dir="ltr">{preview.package.version}</span></h2>
          <p className="text-sm text-ink-muted">{t("publishedBy", { publisher: preview.package.publisher })} · <span className="font-mono break-all" dir="ltr">{preview.package.sha256.slice(0, 16)}</span></p>
        </div>
        <Link href="/settings/integrations/library" className="px-2 py-2 font-semibold text-brand underline-offset-4 hover:underline">{t("back")}</Link>
      </div>
      <p dir="auto" className="max-w-3xl">{textOf(preview.package.description, lang)}</p>
      {preview.installedVersion && (
        <section aria-labelledby="more-heading" className="space-y-1 rounded-control border border-warn p-3">
          <h3 id="more-heading" className="font-bold">{t("upgradeFrom", { version: preview.installedVersion })}</h3>
          {preview.more?.any ? (
            <ul className="list-disc ps-5 text-sm">
              {(["permissions", "hosts", "secrets", "settings", "scripts", "writes", "runbooks"] as const).filter((k) => preview.more![k].length > 0).map((k) => (
                <li key={k}>{t(`more.${k}`)}: <span dir="ltr">{preview.more![k].join(", ")}</span></li>
              ))}
            </ul>
          ) : <p className="text-sm">{t("asksNothingMore")}</p>}
        </section>
      )}
      <DeclarationView declaration={preview.declaration} />
      {preview.connectors.length > 0 && (
        <section aria-labelledby="connectors-heading" className="space-y-2">
          <h3 id="connectors-heading" className="text-lg font-bold">{t("connectorsHeading")}</h3>
          {preview.connectors.map((c) => (
            <div key={c.key} className="space-y-1">
              <p className="font-semibold" dir="auto">{textOf(c.name, lang) || c.key} <span className="font-mono text-sm" dir="ltr">{c.baseUrl}</span></p>
              <ul className="list-disc ps-5 text-sm">
                {c.operations.map((o) => <li key={o.key}><span dir="auto">{textOf(o.name, lang)}</span> <span className="font-mono" dir="ltr">{o.method} {o.path}</span></li>)}
              </ul>
            </div>
          ))}
        </section>
      )}
      {preview.scripts.length > 0 && (
        <section aria-labelledby="scripts-heading" className="space-y-2">
          <h3 id="scripts-heading" className="text-lg font-bold">{t("scriptsHeading")}</h3>
          <ul className="space-y-1 text-sm">
            {preview.scripts.map((s) => (
              <li key={s.key}>
                <span className="font-semibold" dir="auto">{textOf(s.name, lang) || s.key}</span>: {t("scriptAccess", { role: s.role, scopes: s.scopes.join(", ") || "—", hosts: s.hosts.join(", ") || "—" })}
                {s.schedule && <> · {t("scriptSchedule", { schedule: s.schedule })}</>}
              </li>
            ))}
          </ul>
        </section>
      )}
      <PackageRunbooks preview={preview} />
      <section aria-labelledby="items-heading" className="space-y-2">
        <h3 id="items-heading" className="text-lg font-bold">{t("itemsHeading")}</h3>
        <ul className="space-y-1">
          {preview.items.map((i) => (
            <li key={i.choice}>{t(`kinds.${i.kind}`)}: <span dir="auto">{textOf(i.name, lang) || i.key}</span> · {i.exists ? t("exists") : t("new")}</li>
          ))}
        </ul>
      </section>
      {preview.problems.length > 0 && (
        <div role="alert" className="space-y-1 rounded-control border border-bad p-3">
          <p className="font-semibold">{t("problemsHeading")}</p>
          <ul className="list-disc ps-5 text-sm">{preview.problems.map((p, i) => <li key={i}><span dir="auto">{p.message}</span></li>)}</ul>
        </div>
      )}
      {preview.package.status === "Pending" ? <LibraryApproval preview={preview} csrfToken={session.data.csrfToken} /> : <p>{t(`packageStatuses.${preview.package.status}`)}</p>}
    </article>
  );
}
