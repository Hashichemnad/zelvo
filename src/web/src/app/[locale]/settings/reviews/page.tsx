import { getTranslations, setRequestLocale } from "next-intl/server";
import { ReviewSettingsForm } from "@/components/reviews/Reviews";
import { getJsonAs } from "@/lib/api";
import type { ReviewSettings } from "@/lib/reviews";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/reviews">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "settings.sections.reviews" });
  return { title: t("title") };
}

/** Settings → Post-incident reviews (task P1, settings.manage): offered or required, self-approval and the number prefix. */
export default async function ReviewSettingsPage({ params }: PageProps<"/[locale]/settings/reviews">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/reviews`);
  const [t, tSection] = await Promise.all([
    getTranslations({ locale, namespace: "reviews.settings" }),
    getTranslations({ locale, namespace: "settings.sections.reviews" }),
  ]);
  const permissions = user?.permissions ?? [];
  const value = permissions.includes("settings.manage") && permissions.includes("reviews.read")
    ? await getJsonAs<ReviewSettings>("/api/v1/settings/reviews", session.data.accessToken, tenant)
    : null;
  return (
    <section aria-labelledby="review-settings-heading" className="space-y-6">
      <h2 id="review-settings-heading" className="text-2xl font-bold">{tSection("title")}</h2>
      {!value ? <p role="alert">{t("noAccess")}</p> : (
        <>
          <p className="max-w-2xl">{t("intro")}</p>
          <ReviewSettingsForm value={value} csrfToken={session.data.csrfToken} />
        </>
      )}
    </section>
  );
}
