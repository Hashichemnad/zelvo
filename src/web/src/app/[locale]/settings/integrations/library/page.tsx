import { getTranslations, setRequestLocale } from "next-intl/server";
import { LibraryImport, PackageLink } from "@/components/settings/library/Library";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { formatDateTime } from "@/lib/format";
import { textOf, type LibraryState } from "@/lib/library";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/integrations/library">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "library" });
  return { title: t("title") };
}

/**
 * Settings → Integrations → Library (module 27, task X3; integrations.manage): installed connector
 * packages with their status, packages waiting for approval, and importing a signed .connector
 * file by upload or from the updates inbox.
 */
export default async function LibraryPage({ params }: PageProps<"/[locale]/settings/integrations/library">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/integrations/library`);
  const t = await getTranslations({ locale, namespace: "library" });
  const state = (user?.permissions ?? []).includes("integrations.manage")
    ? await getJsonAs<LibraryState>("/api/v1/library", session.data.accessToken, tenant)
    : null;
  if (!state) return <p role="alert">{t("unavailable")}</p>;
  const lang = locale as "en" | "ar";
  const display = { locale: lang, ...(await getDisplayFormat()) };
  const cell = "border-b border-line px-3 py-2 text-start align-top";
  return (
    <div className="space-y-6">
      <p className="max-w-3xl">{t("intro")}</p>
      <section aria-labelledby="installed-heading" className="space-y-2">
        <h2 id="installed-heading" className="text-xl font-bold">{t("installedHeading")}</h2>
        {state.installed.length === 0 ? <p>{t("noneInstalled")}</p> : (
          <div className="overflow-x-auto rounded-card border border-line bg-surface shadow-card" tabIndex={0} role="region" aria-label={t("installedHeading")}>
            <table className="w-full min-w-[32rem] border-collapse text-sm [&_thead_th]:bg-surface-muted [&_thead_th]:font-semibold [&_thead_th]:text-ink-muted [&_tbody_tr:hover]:bg-surface-muted [&_td>a]:inline-block [&_td>a]:min-h-[24px]" data-testid="library-installed">
              <caption className="sr-only">{t("installedHeading")}</caption>
              <thead><tr>
                <th scope="col" className={cell}>{t("package")}</th>
                <th scope="col" className={cell}>{t("version")}</th>
                <th scope="col" className={cell}>{t("status")}</th>
                <th scope="col" className={cell}>{t("updated")}</th>
              </tr></thead>
              <tbody>
                {state.installed.map((i) => (
                  <tr key={i.key}>
                    <td className={cell}><PackageLink packageKey={i.key}><span dir="auto">{textOf(i.name, lang)}</span></PackageLink> <span className="text-sm text-ink-muted">{i.publisher}</span></td>
                    <td className={cell} dir="ltr">{i.version}</td>
                    <td className={cell}>{t(`installStatuses.${i.status}`)}</td>
                    <td className={cell}>{formatDateTime(new Date(i.updatedAt), display)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
      {state.pending.length > 0 && (
        <section aria-labelledby="pending-heading" className="space-y-2">
          <h2 id="pending-heading" className="text-xl font-bold">{t("pendingHeading")}</h2>
          <ul className="space-y-1">
            {state.pending.map((p) => (
              <li key={p.id}>
                <Link href={`/settings/integrations/library/imports/${p.id}`} className="font-semibold text-brand underline-offset-4 hover:underline">
                  <span dir="auto">{textOf(p.name, lang)}</span> <span dir="ltr">{p.version}</span>
                </Link>
              </li>
            ))}
          </ul>
        </section>
      )}
      <LibraryImport state={state} csrfToken={session.data.csrfToken} />
    </div>
  );
}
