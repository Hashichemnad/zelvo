import { getTranslations, setRequestLocale } from "next-intl/server";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { formatDateTime } from "@/lib/format";
import { textIn } from "@/lib/improvement";
import type { Locale } from "@/lib/incidents";
import type { MySurvey } from "@/lib/surveys";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/surveys">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "surveys.mine" });
  return { title: t("title") };
}

/** The surveys the signed-in person was asked to answer (task P3), newest first. */
export default async function MySurveysPage({ params }: PageProps<"/[locale]/surveys">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant } = await requireSignedIn(locale, `/${locale}/surveys`);
  const t = await getTranslations({ locale, namespace: "surveys.mine" });
  const [surveys, format] = await Promise.all([
    getJsonAs<MySurvey[]>("/api/v1/me/surveys", session.data.accessToken, tenant),
    getDisplayFormat(),
  ]);
  const display = { locale, ...format };
  return (
    <section aria-labelledby="my-surveys-heading" className="space-y-6">
      <h1 id="my-surveys-heading" className="text-3xl font-bold text-brand">{t("title")}</h1>
      <p className="max-w-3xl">{t("intro")}</p>
      {!surveys ? <p role="alert">{t("unavailable")}</p> : surveys.length === 0 ? <p role="status">{t("empty")}</p> : (
        <ul className="space-y-3" data-testid="my-surveys">
          {surveys.map((s) => (
            <li key={s.invitationId} className="space-y-1 rounded-lg border border-line p-4">
              <Link href={`/surveys/${s.invitationId}`} className="text-lg font-semibold text-brand underline-offset-4 hover:underline" dir="auto">{textIn(s.name, locale as Locale)}</Link>
              <p className="text-sm">
                {s.ticketNumber && <><span>{t("about")}</span> <span className="font-mono" dir="ltr">{s.ticketNumber}</span> · </>}
                {t("until", { date: formatDateTime(new Date(s.expiresAt), display) })}
                {s.anonymous && <> · {t("anonymous")}</>}
              </p>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}
