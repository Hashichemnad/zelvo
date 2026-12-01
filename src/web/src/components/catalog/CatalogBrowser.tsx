import { useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";
import { textOf } from "@/lib/directory";
import { type CatalogBrowse, type PublishedServiceSummary } from "@/lib/catalog";
import type { DigitSystem } from "@/lib/format";
import { formatNumber } from "@/lib/format";
import type { Locale } from "@/lib/incidents";
import { Localized } from "@/components/directory/common";
import { Search } from "lucide-react";
import { fieldInput } from "@/components/forms/ui";
// Server component: class strings only from plain modules (Field.tsx is a client module).
import { Badge, buttonClass, EmptyState } from "@/components/ui";
import { ServiceIconGlyph } from "./serviceIcons";

/** The fee of a service as people read it: "Free" or the amount in AED, in the user's digits. */
export function FeeText({ paid, amountAed, locale, digits }: { paid: boolean; amountAed: number | null; locale: Locale; digits: DigitSystem }) {
  const t = useTranslations("catalog.browse");
  if (!paid) return <>{t("free")}</>;
  return <>{t("fee", { amount: amountAed === null ? "" : formatNumber(amountAed, locale, digits) })}</>;
}

/** A service's icon or image as a tile; decorative, as the name carries the meaning. */
export function ServiceIcon({ service }: { service: Pick<PublishedServiceSummary, "id" | "icon" | "imageFileId"> }) {
  return service.imageFileId ? (
    // eslint-disable-next-line @next/next/no-img-element -- service images come through the API proxy
    <img src={`/bff/api/v1/catalog/published/${service.id}/files/${service.imageFileId}`} alt="" className="size-12 shrink-0 rounded-control border border-line object-cover" />
  ) : (
    <span aria-hidden="true" className="grid size-12 shrink-0 place-items-center rounded-control bg-brand-soft text-brand"><ServiceIconGlyph icon={service.icon} /></span>
  );
}

/** One service as a card in the catalog: icon, name, summary, fee, days and sub-services. */
export function ServiceTile({ service, locale, digits }: { service: PublishedServiceSummary; locale: Locale; digits: DigitSystem }) {
  const t = useTranslations("catalog.browse");
  return (
    <li className="relative flex gap-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card transition duration-(--motion-duration) focus-within:border-brand hover:border-brand hover:shadow-raised" data-testid="catalog-service">
      <ServiceIcon service={service} />
      <div className="min-w-0 space-y-1">
        {/* The name is the link; its area covers the whole card (one target, one name). */}
        <Link href={`/catalog/${service.id}`} className="text-lg font-semibold text-brand underline-offset-4 after:absolute after:inset-0 after:rounded-card hover:underline focus-visible:outline-none">
          <Localized text={service.name} locale={locale} />
        </Link>
        {textOf(service.summary, locale) && <p className="text-ink-muted"><Localized text={service.summary} locale={locale} /></p>}
        <p className="flex flex-wrap gap-2 pt-1">
          {service.type === "External" ? <Badge>{t("external")}</Badge> : <Badge tone={service.paid ? "neutral" : "ok"}><FeeText paid={service.paid} amountAed={service.amountAed} locale={locale} digits={digits} /></Badge>}
          {service.days !== null && <Badge>{t("days", { count: service.days, days: formatNumber(service.days, locale, digits) })}</Badge>}
          {service.subServiceCount > 0 && <Badge>{t("subServices", { count: service.subServiceCount })}</Badge>}
          {service.state === "Suspended" && <Badge tone="warn" dot>{t("suspended")}</Badge>}
        </p>
      </div>
    </li>
  );
}

/**
 * The catalog for requesters and visitors (task C2): a filter box, the catalogs as links and the
 * services the caller may see. Plain links and a GET form, so it works without scripts too.
 */
export function CatalogBrowser({ data, query, catalogId, locale, digits }: { data: CatalogBrowse; query: string; catalogId: string | null; locale: Locale; digits: DigitSystem }) {
  const t = useTranslations("catalog.browse");
  return (
    <div className="space-y-6">
      <form role="search" method="get" className="flex flex-wrap items-end gap-2 rounded-card border border-line bg-surface p-(--space-card) shadow-card" aria-label={t("searchLabel")}>
        <div className="min-w-0 flex-1 basis-56 space-y-1">
          <label htmlFor="catalog-q" className="block font-semibold">{t("searchLabel")}</label>
          <div className="relative">
            <Search aria-hidden="true" className="pointer-events-none absolute start-3 top-1/2 size-4 -translate-y-1/2 text-ink-muted" />
            <input id="catalog-q" name="q" type="search" defaultValue={query} dir="auto" className={`${fieldInput} ps-9`} />
          </div>
        </div>
        {catalogId && <input type="hidden" name="catalog" value={catalogId} />}
        <button type="submit" className={buttonClass("primary")}>{t("search")}</button>
      </form>
      {data.catalogs.length > 0 && (
        <nav aria-label={t("catalogs")}>
          <ul className="flex flex-wrap gap-2">
            <li>
              <Link href="/catalog" aria-current={catalogId ? undefined : "page"}
                className={`inline-block rounded-pill border px-3 py-1 text-sm font-semibold ${catalogId ? "border-line bg-surface text-ink hover:border-brand" : "border-brand bg-brand text-on-brand"}`}>{t("allCatalogs")}</Link>
            </li>
            {data.catalogs.map((c) => (
              <li key={c.id}>
                <Link href={`/catalog?catalog=${c.id}`} aria-current={catalogId === c.id ? "page" : undefined}
                  className={`inline-block rounded-pill border px-3 py-1 text-sm font-semibold ${catalogId === c.id ? "border-brand bg-brand text-on-brand" : "border-line bg-surface text-ink hover:border-brand"}`}>
                  <Localized text={c.name} locale={locale} /> <span className="font-normal">({formatNumber(c.serviceCount, locale, digits)})</span>
                </Link>
              </li>
            ))}
          </ul>
        </nav>
      )}
      {data.services.length === 0 ? (
        <div data-testid="catalog-empty"><EmptyState title={query ? t("noMatches") : t("empty")} icon={<Search className="size-6" />} /></div>
      ) : (
        <ul className="grid gap-3 sm:grid-cols-2 xl:grid-cols-3" aria-label={t("services")}>
          {data.services.map((s) => <ServiceTile key={s.id} service={s} locale={locale} digits={digits} />)}
        </ul>
      )}
    </div>
  );
}
