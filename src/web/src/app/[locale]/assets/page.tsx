import { getTranslations, setRequestLocale } from "next-intl/server";
import { AssetTable } from "@/components/assets/AssetTable";
import { AssetsNav } from "@/components/assets/AssetsNav";
import { EmptyState, FilterCheck, FilterInput, FilterPanel, FilterSelect, PageHeader, Pagination, buttonClass } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { assetStates, type AssetPage, type AssetSettings } from "@/lib/assets";
import { getDisplayFormat } from "@/lib/display";
import { activeCount, listHref, readListQuery } from "@/lib/list-query";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/assets">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "assets.list" });
  return { title: t("title") };
}

const filterKeys = ["q", "state", "warrantyEnding"] as const;

/**
 * Assets for staff (task G3, assets.read): search, state and warranty filters, and label sheets
 * (task U2: on the list pattern). The asset list has no server-side sort.
 */
export default async function AssetsPage({ params, searchParams }: PageProps<"/[locale]/assets">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/assets`);
  const [t, tStates] = await Promise.all([getTranslations({ locale, namespace: "assets.list" }), getTranslations({ locale, namespace: "assets.states" })]);
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("assets.read") && !permissions.includes("assets.manage")) {
    return (
      <section className="space-y-4">
        <h1 className="text-3xl font-bold text-brand">{t("title")}</h1>
        <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>
      </section>
    );
  }

  const query = readListQuery(await searchParams, [...filterKeys, "page"], 200);
  if (query.state && !(assetStates as readonly string[]).includes(query.state)) delete query.state;
  if (query.warrantyEnding && query.warrantyEnding !== "true") delete query.warrantyEnding;
  const pageNumber = Number(query.page);
  const page = Number.isInteger(pageNumber) && pageNumber > 0 && pageNumber < 10000 ? pageNumber : 1;
  delete query.page;
  const token = session.data.accessToken;
  const [assets, settings, format] = await Promise.all([
    getJsonAs<AssetPage>(`/api/v1/assets?${new URLSearchParams({ ...query, page: String(page), pageSize: "25" })}`, token, tenant),
    getJsonAs<AssetSettings>("/api/v1/assets/settings", token, tenant),
    getDisplayFormat(),
  ]);

  return (
    <section aria-labelledby="assets-heading" className="space-y-(--space-gap)">
      <PageHeader
        title={<span id="assets-heading">{t("title")}</span>}
        description={t("intro")}
        actions={permissions.includes("assets.manage") && <Link href="/assets/new" className={buttonClass("primary")}>{t("new")}</Link>}
      />
      <AssetsNav current="assets" />
      <FilterPanel label={t("filters")} active={activeCount(query, filterKeys)} clearHref="/assets">
        <FilterInput label={t("search")} name="q" value={query.q} />
        <FilterSelect label={t("state")} name="state" value={query.state}>
          <option value="">{t("anyState")}</option>
          {assetStates.map((s) => <option key={s} value={s}>{tStates(s)}</option>)}
        </FilterSelect>
        <FilterCheck label={t("warrantyEnding")} name="warrantyEnding" checked={query.warrantyEnding === "true"} />
      </FilterPanel>
      {!assets ? (
        <p role="alert">{t("unavailable")}</p>
      ) : assets.items.length === 0 ? (
        <EmptyState title={t("count", { count: 0 })} />
      ) : (
        <>
          <p role="status" className="text-sm text-ink-muted">{t("count", { count: assets.totalCount })}</p>
          <AssetTable items={assets.items} csrfToken={session.data.csrfToken} display={{ locale, ...format }} warningDays={settings?.expiryWarningDays ?? 30} />
          <Pagination page={assets.page} pageSize={assets.pageSize} totalCount={assets.totalCount} href={(n) => listHref("/assets", query, { page: String(n) })} />
        </>
      )}
    </section>
  );
}
