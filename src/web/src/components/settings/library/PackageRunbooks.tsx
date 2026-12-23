import { useLocale, useTranslations } from "next-intl";
import { ownHosts, textOf, type LibraryPreview } from "@/lib/library";

/**
 * The runbooks a package brings (task R3), before it is approved: what each fixes, the risk it proposes,
 * its steps and exactly what they use and reach. They are installed as drafts a second person approves.
 */
export function PackageRunbooks({ preview }: { preview: LibraryPreview }) {
  const t = useTranslations("library");
  const risk = useTranslations("runbooks.risk");
  const locale = useLocale() as "en" | "ar";
  if (preview.runbooks.length === 0) return null;
  const own = ownHosts(preview.declaration, locale);
  return (
    <section aria-labelledby="runbooks-heading" className="space-y-2" data-testid="package-runbooks">
      <h3 id="runbooks-heading" className="text-lg font-bold">{t("runbooksHeading")}</h3>
      <p className="max-w-3xl text-sm text-ink-muted">{t("runbooksHelp")}</p>
      <ul className="space-y-3">
        {preview.runbooks.map((r) => (
          <li key={r.key} className="space-y-1 rounded-card border border-line p-3 text-sm">
            <p className="text-base font-semibold"><bdi>{textOf(r.name, locale) || r.key}</bdi> · {risk(r.proposedRisk)}</p>
            <p dir="auto">{textOf(r.description, locale)}</p>
            <ol className="list-decimal ps-5">{r.stepNames.map((s, i) => <li key={i}><bdi>{textOf(s, locale)}</bdi></li>)}</ol>
            <p>{r.changesSystems ? t("runbookChanges") : t("runbookReads")}</p>
            <p>{t("runbookUses")}: <span dir="ltr" className="break-words font-mono">{[...r.steps, ...r.hosts.filter((h) => !h.startsWith("{{")), ...r.permissions].join(", ")}</span></p>
            {r.hosts.some((h) => h.startsWith("{{")) && <p>{t("ownHosts", { settings: own })}</p>}
          </li>
        ))}
      </ul>
    </section>
  );
}
