import { getTranslations, setRequestLocale } from "next-intl/server";
import { ScriptsPanel } from "@/components/scripts/ScriptsPanel";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import type { ScriptOptions, ScriptSettings, ScriptSummary } from "@/lib/scripts";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/scripts">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "settings.sections.scripts" });
  return { title: t("title") };
}

/** Settings → Scripts (task X1, module 28, scripts.manage): sandboxed server-side scripts. */
export default async function ScriptsSettingsPage({ params }: PageProps<"/[locale]/settings/scripts">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/scripts`);
  const [t, tSection] = await Promise.all([
    getTranslations({ locale, namespace: "scripts" }),
    getTranslations({ locale, namespace: "settings.sections.scripts" }),
  ]);
  const permissions = user?.permissions ?? [];
  const canManage = permissions.includes("scripts.manage");
  const token = session.data.accessToken;
  const [scripts, options, settings, display] = canManage
    ? await Promise.all([
        getJsonAs<ScriptSummary[]>("/api/v1/scripts", token, tenant),
        getJsonAs<ScriptOptions>("/api/v1/scripts/options", token, tenant),
        getJsonAs<ScriptSettings>("/api/v1/settings/scripts", token, tenant),
        getDisplayFormat(),
      ])
    : [null, null, null, null];

  return (
    <section aria-labelledby="scripts-heading" className="space-y-6">
      <h2 id="scripts-heading" className="text-2xl font-bold">{tSection("title")}</h2>
      {!scripts || !options || !settings || !display ? (
        <p role="alert">{t("noAccess")}</p>
      ) : (
        <>
          <p className="max-w-3xl">{t("intro")}</p>
          <ScriptsPanel scripts={scripts} options={options} settings={settings} canApprove={permissions.includes("scripts.approve")}
            csrfToken={session.data.csrfToken} display={{ locale, ...display }} />
        </>
      )}
    </section>
  );
}
