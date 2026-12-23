import { getLocale, getTranslations } from "next-intl/server";
import { ownHosts, textOf, type ConnectorDeclaration } from "@/lib/library";

/** What a connector package declares it reads and writes (decision 20), as the administrator approves it. */
export async function DeclarationView({ declaration }: { declaration: ConnectorDeclaration }) {
  const t = await getTranslations("library.declaration");
  const lang = (await getLocale()) as "en" | "ar";
  const own = ownHosts(declaration, lang);
  const library = await getTranslations("library");
  const none = t("none");
  const uses = (list: { resource: string; fields: string[] }[]) => list.length === 0 ? none : list.map((u) => `${u.resource}: ${u.fields.join(", ")}`).join("; ");
  const fact = "grid gap-1 sm:grid-cols-[14rem_1fr]";
  return (
    <section aria-labelledby="declaration-heading" className="space-y-2" data-testid="declaration">
      <h3 id="declaration-heading" className="text-lg font-bold">{t("heading")}</h3>
      <dl className="space-y-1">
        <div className={fact}><dt className="font-semibold">{t("permissions")}</dt><dd dir="ltr" className="break-words">{declaration.permissions.join(", ") || none}</dd></div>
        <div className={fact}><dt className="font-semibold">{t("reads")}</dt><dd dir="ltr" className="break-words">{uses(declaration.reads)}</dd></div>
        <div className={fact}><dt className="font-semibold">{t("writes")}</dt><dd dir="ltr" className="break-words">{uses(declaration.writes)}</dd></div>
        <div className={fact}><dt className="font-semibold">{t("hosts")}</dt><dd className="break-words">
          {(declaration.hosts.length > 0 || !own) && <span dir="ltr" className="block">{declaration.hosts.join(", ") || none}</span>}
          {own && <span className="block">{library("ownHosts", { settings: own })}</span>}
        </dd></div>
        <div className={fact}><dt className="font-semibold">{t("secrets")}</dt><dd className="break-words">{declaration.secrets.map((s) => textOf(s.name, lang) || s.key).join(lang === "ar" ? "، " : ", ") || none}</dd></div>
        <div className={fact}><dt className="font-semibold">{t("settings")}</dt><dd className="break-words">{declaration.settings.map((s) => textOf(s.name, lang) || s.key).join(lang === "ar" ? "، " : ", ") || none}</dd></div>
        <div className={fact}><dt className="font-semibold">{t("scripts")}</dt><dd dir="ltr" className="break-words">{declaration.scripts.join(", ") || none}</dd></div>
        <div className={fact}><dt className="font-semibold">{t("actions")}</dt><dd dir="ltr" className="break-words">{declaration.actions.join(", ") || none}</dd></div>
        <div className={fact}><dt className="font-semibold">{t("runbooks")}</dt><dd dir="ltr" className="break-words">{declaration.runbooks.map((r) => r.key).join(", ") || none}</dd></div>
      </dl>
    </section>
  );
}
