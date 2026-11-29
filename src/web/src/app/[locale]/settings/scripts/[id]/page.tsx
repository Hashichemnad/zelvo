import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { ScriptEditor } from "@/components/scripts/ScriptEditor";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import type { Script, ScriptOptions } from "@/lib/scripts";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/scripts/[id]">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "settings.sections.scripts" });
  return { title: t("title") };
}

/** Settings → Scripts → one script (task X1): draft, approval, test runs, secrets, schedule and runs. */
export default async function ScriptPage({ params }: PageProps<"/[locale]/settings/scripts/[id]">) {
  const { locale, id } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/scripts/${id}`);
  const t = await getTranslations({ locale, namespace: "scripts" });
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("scripts.manage")) {
    return <p role="alert">{t("noAccess")}</p>;
  }
  if (!/^[0-9a-f-]{36}$/i.test(id)) notFound();
  const token = session.data.accessToken;
  const [script, options, display] = await Promise.all([
    getJsonAs<Script>(`/api/v1/scripts/${id}`, token, tenant),
    getJsonAs<ScriptOptions>("/api/v1/scripts/options", token, tenant),
    getDisplayFormat(),
  ]);
  if (!script || !options) notFound();
  const name = script.name[locale as "en" | "ar"] ?? script.name.en ?? script.name.ar ?? script.key;

  return (
    <section aria-labelledby="script-heading" className="space-y-6">
      <p><Link href="/settings/scripts" className="underline">{t("back")}</Link></p>
      <h2 id="script-heading" className="text-2xl font-bold">{name}</h2>
      <ScriptEditor initial={script} options={options} canApprove={permissions.includes("scripts.approve")} csrfToken={session.data.csrfToken} display={{ locale, ...display }} />
    </section>
  );
}
