import { useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";
import { Localized } from "@/components/directory/common";
import { MarkdownView } from "@/components/knowledge/MarkdownView";
import { inLanguage, type Locale } from "@/lib/incidents";
import { textOf } from "@/lib/directory";
import { formatNumber, type DigitSystem } from "@/lib/format";
import type { PublishedService } from "@/lib/catalog";
import { Badge, buttonClass } from "@/components/ui";
import { FeeText, ServiceIcon, ServiceTile } from "./CatalogBrowser";

const sectionCard = "space-y-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card";

/**
 * A service's card for requesters (module 2): what it is, documents with templates, the steps of
 * the journey, fee and time, channels and audience, partners, the FAQ, its main service and
 * sub-services, related and prerequisite services, and how to request it.
 */
export function ServiceView({ service, locale, digits, signInHref }: { service: PublishedService; locale: Locale; digits: DigitSystem; signInHref: string }) {
  const t = useTranslations("catalog.service");
  const tEditor = useTranslations("catalog.editor");
  const description = inLanguage(service.description, locale);
  const fileUrl = (fileId: string) => `/bff/api/v1/catalog/published/${service.id}/files/${fileId}`;
  const missingPrerequisite = service.prerequisites.some((p) => !p.completed);
  return (
    <article aria-labelledby="service-heading" className="space-y-8" data-testid="service-view">
      <header className="space-y-4 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card">
        {service.parent && (
          <Link href={`/catalog/${service.parent.id}`} className="text-sm font-semibold text-brand underline-offset-4 hover:underline">
            <Localized text={service.parent.name} locale={locale} />
          </Link>
        )}
        <div className="flex gap-4">
          <ServiceIcon service={service} />
          <div className="min-w-0 space-y-1">
            <p className="font-mono text-sm text-ink-muted" dir="ltr">{service.code}</p>
            <h1 id="service-heading" className="text-2xl font-bold text-ink md:text-3xl"><Localized text={service.name} locale={locale} /></h1>
            {textOf(service.summary, locale) && <p className="text-lg text-ink-muted"><Localized text={service.summary} locale={locale} /></p>}
          </div>
        </div>

      {service.state === "Suspended" && (
        <p role="alert" className="rounded-control border border-line border-s-4 border-s-warn bg-surface p-3">
          <span className="font-semibold">{t("suspended")}</span> <Localized text={service.suspendedMessage} locale={locale} />
        </p>
      )}

      <div className="flex flex-wrap items-center gap-3">
        {service.type === "External" && service.externalUrl ? (
          <a href={service.externalUrl} rel="noopener noreferrer" target="_blank" className={buttonClass("primary")}>
            {t("openExternal")} <span className="sr-only">{t("newWindow")}</span>
          </a>
        ) : service.mayRequest && !missingPrerequisite ? (
          <Link href={`/catalog/${service.id}/request`} className={buttonClass("primary")}>{t("request")}</Link>
        ) : service.signInToRequest ? (
          <a href={signInHref} className={buttonClass("primary")}>{t("signInToRequest")}</a>
        ) : null}
        {missingPrerequisite && service.mayRequest && <p className="text-warn">{t("prerequisiteFirst")}</p>}
      </div>
      </header>

      <div className="grid gap-(--space-gap) lg:grid-cols-[minmax(0,1fr)_20rem]">
      <div className="min-w-0 space-y-(--space-gap)">

      {description.value && (
        <section aria-labelledby="service-description" className={sectionCard}>
          <h2 id="service-description" className="text-lg font-semibold">{t("about")}</h2>
          <MarkdownView markdown={description.value} articleId={null} lang={description.lang} dir={description.dir} />
        </section>
      )}

      </div>
      <aside aria-labelledby="service-facts" className="min-w-0 self-start rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card lg:col-start-2 lg:row-span-2 lg:row-start-1">
      <h2 id="service-facts" className="sr-only">{t("facts")}</h2>
      <dl className="grid gap-y-3">
        {service.type === "Internal" && (
          <div>
            <dt className="text-sm text-ink-muted">{t("fee")}</dt>
            <dd>
              <FeeText paid={service.fee.paid} amountAed={service.fee.amountAed} locale={locale} digits={digits} />
              {textOf(service.fee.notes, locale) && <span className="block text-sm text-ink-muted"><Localized text={service.fee.notes} locale={locale} /></span>}
            </dd>
          </div>
        )}
        {service.days !== null && (
          <div>
            <dt className="text-sm text-ink-muted">{t("time")}</dt>
            <dd>{t("days", { count: service.days, days: formatNumber(service.days, locale, digits) })}</dd>
          </div>
        )}
        {service.channels.length > 0 && (
          <div>
            <dt className="text-sm text-ink-muted">{t("channels")}</dt>
            <dd>{service.channels.map((c) => tEditor(`channelNames.${c}`)).join(locale === "ar" ? "، " : ", ")}</dd>
          </div>
        )}
        {service.audiences.length > 0 && (
          <div>
            <dt className="text-sm text-ink-muted">{t("audience")}</dt>
            <dd>{service.audiences.map((a) => tEditor(`audienceNames.${a}`)).join(locale === "ar" ? "، " : ", ")}</dd>
          </div>
        )}
        {service.department && (
          <div>
            <dt className="text-sm text-ink-muted">{t("department")}</dt>
            <dd><Localized text={service.department} locale={locale} /></dd>
          </div>
        )}
        {service.partners.length > 0 && (
          <div>
            <dt className="text-sm text-ink-muted">{t("partners")}</dt>
            <dd>
              <ul>
                {service.partners.map((p, i) => <li key={i}><Localized text={p.name} locale={locale} /> <span className="text-sm text-ink-muted">({tEditor(`partnerKinds.${p.kind}`)})</span></li>)}
              </ul>
            </dd>
          </div>
        )}
      </dl>
      </aside>
      <div className="min-w-0 space-y-(--space-gap) lg:col-start-1">

      {service.documents.length > 0 && (
        <section aria-labelledby="service-documents" className={sectionCard}>
          <h2 id="service-documents" className="text-lg font-semibold">{t("documents")}</h2>
          <ul className="space-y-2">
            {service.documents.map((d) => (
              <li key={d.key} className="rounded-control border border-line bg-surface-muted p-3">
                <p className="font-semibold"><Localized text={d.name} locale={locale} /> <span className="text-sm font-normal text-ink-muted">({d.required ? t("mandatory") : t("optional")})</span></p>
                {textOf(d.description, locale) && <p><Localized text={d.description} locale={locale} /></p>}
                {d.fileTypes.length > 0 && <p className="text-sm text-ink-muted">{t("fileTypes")} <span dir="ltr">{d.fileTypes.join(", ")}</span></p>}
                {d.templateFileId && <a href={fileUrl(d.templateFileId)} className="text-sm font-semibold text-brand underline">{t("downloadTemplate")}</a>}
              </li>
            ))}
          </ul>
        </section>
      )}

      {service.steps.length > 0 && (
        <section aria-labelledby="service-steps" className={sectionCard}>
          <h2 id="service-steps" className="text-lg font-semibold">{t("steps")}</h2>
          <ol className="space-y-3">
            {service.steps.map((s, i) => (
              <li key={i} className="flex gap-3">
                <span aria-hidden="true" className="grid size-7 shrink-0 place-items-center rounded-pill bg-brand-soft text-sm font-semibold text-brand">{formatNumber(i + 1, locale, digits)}</span>
                <span className="min-w-0">
                <span className="font-semibold"><Localized text={s.name} locale={locale} /></span>
                {textOf(s.description, locale) && <span className="block text-ink-muted"><Localized text={s.description} locale={locale} /></span>}
                </span>
              </li>
            ))}
          </ol>
        </section>
      )}

      {service.kind === "Bundle" && (service.bundleItems?.length ?? 0) > 0 && (
        <section aria-labelledby="service-bundle" className={sectionCard} data-testid="service-bundle">
          <h2 id="service-bundle" className="text-lg font-semibold">{t("bundleItems")}</h2>
          <p className="text-sm text-ink-muted">{t("bundleHint")}</p>
          <ol className="space-y-1">
            {service.bundleItems!.map((item) => (
              <li key={item.service.id}>
                <Link href={`/catalog/${item.service.id}`} className="font-semibold text-brand underline"><Localized text={item.service.name} locale={locale} /></Link>
                <span className="ms-2 text-sm text-ink-muted">({item.required ? t("mandatory") : t("optional")} · {t("bundleStage", { number: item.stage + 1 })})</span>
              </li>
            ))}
          </ol>
        </section>
      )}
      {service.prerequisites.length > 0 && (
        <section aria-labelledby="service-prerequisites" className={sectionCard}>
          <h2 id="service-prerequisites" className="text-lg font-semibold">{t("prerequisites")}</h2>
          <ul className="space-y-1">
            {service.prerequisites.map((p) => (
              <li key={p.service.id}>
                <Link href={`/catalog/${p.service.id}`} className="text-brand underline"><Localized text={p.service.name} locale={locale} /></Link>
                <span className="ms-2"><Badge tone={p.completed ? "ok" : "warn"} dot>{p.completed ? t("completed") : t("notCompleted")}</Badge></span>
              </li>
            ))}
          </ul>
        </section>
      )}

      {service.faq.length > 0 && (
        <section aria-labelledby="service-faq" className={sectionCard}>
          <h2 id="service-faq" className="text-lg font-semibold">{t("faq")}</h2>
          {service.faq.map((f, i) => {
            const answer = inLanguage(f.answer, locale);
            return (
              <details key={i} className="rounded-control border border-line bg-surface-muted p-3">
                <summary className="cursor-pointer font-semibold"><Localized text={f.question} locale={locale} /></summary>
                <p className="mt-2 whitespace-pre-line" lang={answer.lang} dir={answer.dir}>{answer.value}</p>
              </details>
            );
          })}
        </section>
      )}

      </div>
      </div>

      {service.subServices.length > 0 && (
        <section aria-labelledby="service-children" className="space-y-2">
          <h2 id="service-children" className="text-lg font-semibold">{t("subServices")}</h2>
          <ul className="grid gap-3 sm:grid-cols-2">{service.subServices.map((s) => <ServiceTile key={s.id} service={s} locale={locale} digits={digits} />)}</ul>
        </section>
      )}

      {service.related.length > 0 && (
        <section aria-labelledby="service-related" className="space-y-2">
          <h2 id="service-related" className="text-lg font-semibold">{t("related")}</h2>
          <ul className="grid gap-3 sm:grid-cols-2">{service.related.map((s) => <ServiceTile key={s.id} service={s} locale={locale} digits={digits} />)}</ul>
        </section>
      )}
    </article>
  );
}

/**
 * The service beside its request form (UI redesign task U3, the form pattern's side panel): icon,
 * name, fee, time to deliver and the documents to have ready.
 */
export function ServiceSummaryCard({ service, locale, digits }: { service: PublishedService; locale: Locale; digits: DigitSystem }) {
  const t = useTranslations("catalog.service");
  return (
    <section aria-labelledby="service-summary" className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card" data-testid="service-summary">
      <div className="flex items-center gap-3">
        <ServiceIcon service={service} />
        <h2 id="service-summary" className="font-semibold"><Localized text={service.name} locale={locale} /></h2>
      </div>
      {textOf(service.summary, locale) && <p className="text-sm text-ink-muted"><Localized text={service.summary} locale={locale} /></p>}
      <dl className="space-y-2 text-sm">
        {service.type === "Internal" && (
          <div>
            <dt className="text-ink-muted">{t("fee")}</dt>
            <dd className="font-semibold"><FeeText paid={service.fee.paid} amountAed={service.fee.amountAed} locale={locale} digits={digits} /></dd>
          </div>
        )}
        {service.days !== null && (
          <div>
            <dt className="text-ink-muted">{t("time")}</dt>
            <dd className="font-semibold">{t("days", { count: service.days, days: formatNumber(service.days, locale, digits) })}</dd>
          </div>
        )}
      </dl>
      {service.documents.length > 0 && (
        <div className="space-y-1 border-t border-line pt-3 text-sm">
          <h3 className="font-semibold">{t("documents")}</h3>
          <ul className="space-y-1">
            {service.documents.map((d) => (
              <li key={d.key}><Localized text={d.name} locale={locale} /> <span className="text-ink-muted">({d.required ? t("mandatory") : t("optional")})</span></li>
            ))}
          </ul>
        </div>
      )}
    </section>
  );
}
