import { getTranslations, setRequestLocale } from "next-intl/server";
import { TimeList } from "@/components/time/TimeList";
import { Timer } from "@/components/time/Timer";
import { FilterCheck, FilterInput, FilterPanel, PageHeader, Pagination } from "@/components/ui";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { activeCount, listHref, readListQuery } from "@/lib/list-query";
import { requireSignedIn } from "@/lib/signed-in";
import { formatDuration, monthStart, todayIn, type RunningTimer, type TimePage, type TimeSettings } from "@/lib/time";

export async function generateMetadata({ params }: PageProps<"/[locale]/time">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "time" });
  return { title: t("pageTitle") };
}

const keys = ["from", "to", "mine"] as const;
const isDay = (value: string | undefined) => value !== undefined && /^\d{4}-\d{2}-\d{2}$/.test(value);

/**
 * Time (module 30, task T3): the running timer and the time logged, this month's unless another
 * period is chosen: one's own, for team leads also their groups', for executives and
 * administrators everyone's.
 */
export default async function TimePageOfPerson({ params, searchParams }: PageProps<"/[locale]/time">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/time`);
  const t = await getTranslations({ locale, namespace: "time" });
  if (!user?.permissions.includes("time.log")) {
    return <p role="alert">{t(user ? "noAccess" : "unavailable")}</p>;
  }
  const raw = await searchParams;
  const query = readListQuery(raw, [...keys, "page"], 40);
  const display = { locale, ...(await getDisplayFormat()) };
  const today = todayIn(display.timeZone);
  const from = isDay(query.from) ? query.from! : monthStart(today.slice(0, 7));
  const to = isDay(query.to) ? query.to! : "";
  const page = Math.max(1, Math.min(10_000, Number(query.page) || 1));
  const search = new URLSearchParams({ from, ...(to ? { to } : {}), ...(query.mine ? { person: user.id } : {}), ...(query.client ? { client: query.client } : {}), page: String(page), pageSize: "50" });
  const token = session.data.accessToken;
  const [time, settings, timer] = await Promise.all([
    getJsonAs<TimePage>(`/api/v1/time-entries?${search}`, token, tenant),
    getJsonAs<TimeSettings>("/api/v1/settings/time", token, tenant),
    getJsonAs<RunningTimer>("/api/v1/me/timer", token, tenant),
  ]);
  const length = (minutes: number) => formatDuration(minutes, t, locale, display.digits);
  const shared = { workTypes: settings?.workTypes ?? [], today, display, csrfToken: session.data.csrfToken };
  return (
    <section aria-labelledby="time-heading" className="space-y-(--space-gap)">
      <PageHeader title={t("pageTitle")} titleId="time-heading" description={t("pageIntro")} />
      <Timer ticketId={null} timer={timer} {...shared} />
      <FilterPanel label={t("filters.label")} active={activeCount(query, keys)} clearHref="/time">
        <FilterInput label={t("filters.from")} name="from" type="date" value={from} />
        <FilterInput label={t("filters.to")} name="to" type="date" value={to} />
        <FilterCheck label={t("filters.mine")} name="mine" checked={query.mine === "true"} />
      </FilterPanel>
      {!time || !settings ? <p role="alert">{t("unavailable")}</p> : (
        <>
          <p className="font-semibold" data-testid="time-total">{t("totals", { total: length(time.total.minutes), billable: length(time.total.billableMinutes), other: length(time.total.nonBillableMinutes) })}</p>
          <TimeList entries={time.items} tasks={[]} withTicket caption={t("pageTitle")} {...shared} />
          <Pagination page={page} pageSize={time.pageSize} totalCount={time.totalCount} href={(p) => listHref("/time", query, { page: String(p) })} />
        </>
      )}
    </section>
  );
}
