import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { DeclarationView } from "@/components/settings/library/DeclarationView";
import { LibraryConfiguration, RemovePackageButton } from "@/components/settings/library/Library";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { formatDateTime } from "@/lib/format";
import { textOf, type LibraryInstall } from "@/lib/library";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/integrations/library/[key]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "library" });
  return { title: t("title") };
}

/**
 * An installed connector package (task X3): its status and version, what it made and whether each
 * is on (lookups with their items and last read), its settings and secrets (never shown), its
 * versions and removing it.
 */
export default async function LibraryInstallPage({ params }: PageProps<"/[locale]/settings/integrations/library/[key]">) {
  const { locale, key } = await params;
  if (!/^[a-z][a-z0-9-]{1,39}$/.test(key)) notFound();
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/integrations/library/${key}`);
  const t = await getTranslations({ locale, namespace: "library" });
  if (!(user?.permissions ?? []).includes("integrations.manage")) return <p role="alert">{t("unavailable")}</p>;
  const install = await getJsonAs<LibraryInstall>(`/api/v1/library/installs/${key}`, session.data.accessToken, tenant);
  if (!install) notFound();
  const lang = locale as "en" | "ar";
  const display = { locale: lang, ...(await getDisplayFormat()) };
  return (
    <article aria-labelledby="install-heading" className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <h2 id="install-heading" className="text-xl font-bold" dir="auto">{textOf(install.package.name, lang)} <span dir="ltr">{install.package.version}</span></h2>
          <p data-testid="install-status">{t(`installStatuses.${install.status}`)}</p>
        </div>
        <Link href="/settings/integrations/library" className="px-2 py-2 font-semibold text-brand underline-offset-4 hover:underline">{t("back")}</Link>
      </div>
      <section aria-labelledby="made-heading" className="space-y-2">
        <h3 id="made-heading" className="text-lg font-bold">{t("madeHeading")}</h3>
        <ul className="space-y-1">
          {install.items.map((i) => (
            <li key={`${i.kind}-${i.key}`}>
              {t(`kinds.${i.kind}`)}: {i.kind === "Runbook"
                ? <><Link href={`/runbooks/${i.entityId}`} className="font-semibold text-brand underline-offset-4 hover:underline"><bdi>{i.name ?? i.key}</bdi></Link> · {i.on ? t("runbookOn") : t("runbookDraft")}</>
                : <><span dir="auto">{i.name ?? i.key}</span> · {i.on ? t("on") : t("off")}</>}
              {i.kind === "Lookup" && <> · {t("lookupItems", { count: i.items ?? 0 })}{i.refreshedAt && <> · {t("readAt", { at: formatDateTime(new Date(i.refreshedAt), display) })}</>}</>}
              {i.error && <span className="block text-sm text-bad" dir="auto">{i.error}</span>}
            </li>
          ))}
        </ul>
        {install.status === "Active" && install.items.some((i) => i.kind === "Runbook" && !i.on) && <p className="text-sm text-ink-muted">{t("runbooksNext")}</p>}
      </section>
      {install.status !== "Removed" && <LibraryConfiguration install={install} csrfToken={session.data.csrfToken} />}
      <DeclarationView declaration={install.declaration} />
      <section aria-labelledby="versions-heading" className="space-y-1">
        <h3 id="versions-heading" className="text-lg font-bold">{t("versionsHeading")}</h3>
        <ul className="space-y-1">
          {install.versions.map((v) => <li key={v.id}><span dir="ltr">{v.version}</span> · {t(`packageStatuses.${v.status}`)} · {formatDateTime(new Date(v.importedAt), display)}</li>)}
        </ul>
      </section>
      {install.status !== "Removed" && <RemovePackageButton packageKey={install.key} csrfToken={session.data.csrfToken} />}
    </article>
  );
}
