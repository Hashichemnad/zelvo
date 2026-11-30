import { getTranslations, setRequestLocale } from "next-intl/server";
import { ExperienceTargetsEditor } from "@/components/surveys/Surveys";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import type { ExperienceTarget, Survey } from "@/lib/surveys";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/experience-targets">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "settings.sections.experienceTargets" });
  return { title: t("title") };
}

/** Settings → Experience targets (task P3, xla.manage): XLAs shown beside SLAs in the dashboards. */
export default async function ExperienceTargetsPage({ params }: PageProps<"/[locale]/settings/experience-targets">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/experience-targets`);
  const [t, tSection] = await Promise.all([
    getTranslations({ locale, namespace: "surveys.targets" }),
    getTranslations({ locale, namespace: "settings.sections.experienceTargets" }),
  ]);
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("xla.manage")) {
    return <section className="space-y-4"><h2 className="text-2xl font-bold">{tSection("title")}</h2><p role="alert">{t("noAccess")}</p></section>;
  }
  const token = session.data.accessToken;
  const [targets, surveys] = await Promise.all([
    getJsonAs<ExperienceTarget[]>("/api/v1/experience-targets", token, tenant),
    permissions.includes("surveys.manage") || permissions.includes("reports.all") ? getJsonAs<Survey[]>("/api/v1/surveys", token, tenant) : Promise.resolve(null),
  ]);
  return (
    <section aria-labelledby="xla-heading" className="space-y-6">
      <h2 id="xla-heading" className="text-2xl font-bold">{tSection("title")}</h2>
      <p className="max-w-3xl">{t.rich("intro", { link: (chunks) => <Link href="/reports/experience" className="font-semibold text-brand underline">{chunks}</Link> })}</p>
      {!targets ? <p role="alert">{t("unavailable")}</p> : (
        <ExperienceTargetsEditor targets={targets} csrfToken={session.data.csrfToken}
          surveys={(surveys ?? []).filter((s) => s.scoreField || s.effortField).map((s) => ({ id: s.id, name: s.name }))} />
      )}
    </section>
  );
}
