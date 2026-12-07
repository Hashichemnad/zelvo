import { notFound } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { ArrowRight, Plus } from "lucide-react";
import { ServiceIconGlyph } from "@/components/catalog/serviceIcons";
import { PageHeader, buttonClass } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { menuHref, type App } from "@/lib/apps";
import { inLanguage, type Locale } from "@/lib/incidents";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/apps/[key]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "apps.home" });
  return { title: t("title") };
}

/** An app's own page (task K3): its menu entries for staff and its portal entries for people who may raise records. */
export default async function AppPage({ params }: PageProps<"/[locale]/apps/[key]">) {
  const { locale, key } = await params;
  setRequestLocale(locale);
  if (!/^[a-z][a-z0-9-]{0,39}$/.test(key)) notFound();
  const { session, tenant } = await requireSignedIn(locale, `/${locale}/apps/${key}`);
  const t = await getTranslations({ locale, namespace: "apps.home" });
  const app = await getJsonAs<App>(`/api/v1/apps/${key}`, session.data.accessToken, tenant);
  if (!app || !app.active) notFound();
  const l = locale as Locale;
  const name = inLanguage(app.name, l);
  const description = inLanguage(app.description, l);

  return (
    <section aria-labelledby="app-home-heading" className="space-y-(--space-gap)">
      <PageHeader
        back={{ href: "/apps", label: t("back") }}
        titleId="app-home-heading"
        title={<span className="inline-flex items-center gap-3"><span aria-hidden="true" className="grid size-10 shrink-0 place-items-center rounded-pill bg-brand-soft text-brand"><ServiceIconGlyph icon={app.icon} className="size-5" /></span><span lang={name.lang} dir={name.dir}>{name.value}</span></span>}
        description={description.value ? <span lang={description.lang} dir={description.dir}>{description.value}</span> : undefined}
      />
      {app.portalEntries.length > 0 && (
        <section aria-labelledby="app-portal-heading" className="space-y-3">
          <h2 id="app-portal-heading" className="text-xl font-semibold">{t("portal")}</h2>
          <ul className="grid gap-4 sm:grid-cols-2" data-testid="app-portal-entries">
            {app.portalEntries.map((entry) => {
              const label = inLanguage(entry.label, l);
              const text = inLanguage(entry.description, l);
              return (
                <li key={entry.key} className="space-y-2 rounded-card border border-line p-(--space-card) bg-surface shadow-card">
                  <h3 className="text-lg font-semibold"><span lang={label.lang} dir={label.dir}>{label.value}</span></h3>
                  {text.value && <p lang={text.lang} dir={text.dir}>{text.value}</p>}
                  <Link href={`/records/${entry.recordType}/new`} className={buttonClass("primary")}><Plus aria-hidden="true" className="size-4" />{t("start")}</Link>
                </li>
              );
            })}
          </ul>
        </section>
      )}
      {app.menuEntries.length > 0 && (
        <nav aria-labelledby="app-menu-heading" className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) shadow-card">
          <h2 id="app-menu-heading" className="text-xl font-semibold">{t("menu")}</h2>
          <ul className="divide-y divide-line" data-testid="app-menu-entries">
            {app.menuEntries.map((entry) => {
              const label = inLanguage(entry.label, l);
              return (
                <li key={entry.key}>
                  <Link href={menuHref(entry, app.listViews)} className="flex items-center justify-between gap-2 py-(--space-row) font-semibold text-brand underline-offset-4 hover:underline">
                    <span lang={label.lang} dir={label.dir}>{label.value}</span>
                    <ArrowRight aria-hidden="true" className="size-4 shrink-0 rtl:rotate-180" />
                  </Link>
                </li>
              );
            })}
          </ul>
        </nav>
      )}
    </section>
  );
}
