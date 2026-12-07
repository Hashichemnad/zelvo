import { getTranslations, setRequestLocale } from "next-intl/server";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import type { App } from "@/lib/apps";
import { inLanguage, type Locale } from "@/lib/incidents";
import { requireSignedIn } from "@/lib/signed-in";
import { ServiceIconGlyph } from "@/components/catalog/serviceIcons";
import { EmptyState, PageHeader } from "@/components/ui";

export async function generateMetadata({ params }: PageProps<"/[locale]/apps">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "apps.home" });
  return { title: t("title") };
}

/** The apps a person may use (task K3): for staff their menu entries, for everyone their portal entries. */
export default async function AppsPage({ params }: PageProps<"/[locale]/apps">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant } = await requireSignedIn(locale, `/${locale}/apps`);
  const t = await getTranslations({ locale, namespace: "apps.home" });
  const apps = ((await getJsonAs<App[]>("/api/v1/apps", session.data.accessToken, tenant)) ?? []).filter((a) => a.active);
  const l = locale as Locale;

  return (
    <section aria-labelledby="apps-home-heading" className="space-y-6">
      <PageHeader titleId="apps-home-heading" title={t("title")} description={t("intro")} />
      {apps.length === 0 ? <EmptyState title={t("none")} /> : (
        <ul className="grid gap-4 sm:grid-cols-2" data-testid="app-cards">
          {apps.map((app) => {
            const name = inLanguage(app.name, l);
            const description = inLanguage(app.description, l);
            return (
              <li key={app.id} className="relative flex items-start gap-3 rounded-card border border-line bg-surface p-(--space-card) shadow-card transition duration-(--motion-duration) hover:border-brand hover:shadow-raised">
                <span aria-hidden="true" className="grid size-10 shrink-0 place-items-center rounded-pill bg-brand-soft text-brand"><ServiceIconGlyph icon={app.icon} className="size-5" /></span>
                <div className="min-w-0 space-y-1">
                  <h2 className="text-lg font-semibold">
                    {/* The link's area covers the card (U3's tile pattern). */}
                    <Link href={`/apps/${app.key}`} className="text-ink after:absolute after:inset-0 after:rounded-card hover:text-brand focus-visible:outline-none focus-visible:after:outline-2 focus-visible:after:outline-offset-2 focus-visible:after:outline-brand"><span lang={name.lang} dir={name.dir}>{name.value}</span></Link>
                  </h2>
                  {description.value && <p className="text-sm text-ink-muted" lang={description.lang} dir={description.dir}>{description.value}</p>}
                </div>
              </li>
            );
          })}
        </ul>
      )}
    </section>
  );
}
