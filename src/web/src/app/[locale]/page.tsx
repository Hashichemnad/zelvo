import { headers } from "next/headers";
import { redirect } from "next/navigation";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { AdminHome } from "@/components/home/AdminHome";
import { ClientHome } from "@/components/home/ClientHome";
import { AgentHome, TeamLeadHome } from "@/components/home/StaffHome";
import { HomeSwitch } from "@/components/home/HomeParts";
import { chooseHome, homesFor } from "@/lib/home";
import { OutageNotice } from "@/components/status-page/OutageNotice";
import type { PortalOutage, PublicStatus } from "@/lib/status-page";
import { LayoutGrid, LifeBuoy, MessageSquareText, Radio, Ticket, Wrench } from "lucide-react";
import { ServiceIconGlyph } from "@/components/catalog/serviceIcons";
import { LinkTile, PortalHero, PortalPage, PortalSection } from "@/components/portal/PortalLayout";
import { PortalSearch } from "@/components/portal/PortalSearch";
import { buttonClass, Card, EmptyState } from "@/components/ui";
import { TicketProgressList } from "@/components/portal/TicketProgress";
import { PortalHappiness } from "@/components/voice/VoiceViews";
import { Link } from "@/i18n/navigation";
import { getDirection, otherLocale, type Locale } from "@/i18n/routing";
import { getJsonAs } from "@/lib/api";
import type { CatalogBrowse } from "@/lib/catalog";
import { getDisplayFormat } from "@/lib/display";
import { textOf } from "@/lib/directory";
import { formatLongDate, type CalendarSystem } from "@/lib/format";
import type { PortalTicketPage } from "@/lib/portal";
import { loadVoiceSettings, optionalSession } from "@/lib/voice-pages";

/**
 * The self-service portal's home (module 4, task D2): "How can we help?" searching the catalog,
 * the knowledge base and the person's own tickets; raising a ticket in one click (report a
 * problem, request a service, contact us); the person's open tickets with their progress; popular
 * services; today's date in both calendars; and the happiness meter (GOV-2). Works for visitors,
 * who see public content and sign in to raise tickets.
 */
export default async function PortalHomePage({ params, searchParams }: PageProps<"/[locale]">) {
  const { locale: rawLocale } = await params;
  const locale = rawLocale as Locale;
  setRequestLocale(locale);
  const other = otherLocale(locale);
  const [t, tWelcome, tOther, display, { session, tenant, user }] = await Promise.all([
    getTranslations({ locale, namespace: "portal" }),
    getTranslations({ locale, namespace: "welcome" }),
    getTranslations({ locale: other, namespace: "portal" }),
    getDisplayFormat(),
    optionalSession(),
  ]);
  const token = session?.data.accessToken ?? "";
  const search = await searchParams;
  const q = typeof search.q === "string" ? String(search.q).slice(0, 200) : "";
  // UI-4, decision 7: the home follows the person's highest role, with a switch to the others.
  const homes = homesFor(user);
  const home = chooseHome(homes, search.home);
  if (session && user && home !== "portal") {
    const context = { user, token, tenant, locale, display: { locale, ...display }, homes };
    if (home === "admin") return <AdminHome user={user} token={token} tenant={tenant} locale={locale} display={display} homes={homes} />;
    if (home === "client") return <ClientHome {...context} />;
    return home === "lead" ? <TeamLeadHome {...context} /> : <AgentHome {...context} />;
  }
  const [open, catalog, voice, outages, status] = await Promise.all([
    session ? getJsonAs<PortalTicketPage>("/api/v1/me/tickets?open=true&pageSize=4", token, tenant) : Promise.resolve(null),
    getJsonAs<CatalogBrowse>("/api/v1/catalog/published?topLevel=true", token, tenant),
    loadVoiceSettings(token, tenant),
    // Task N3: active outages before a ticket is raised, and the status page's own host.
    getJsonAs<PortalOutage[]>("/api/v1/portal/outages", token, tenant),
    getJsonAs<Pick<PublicStatus, "host">>("/api/v1/public/status", "", tenant),
  ]);
  // Decision 6: the status page's own host (for example status.example.ae) shows the status page at its root.
  const host = (await headers()).get("host")?.toLowerCase().replace(/:\d+$/, "");
  if (status?.host && host === status.host) {
    redirect(`/${locale}/status`);
  }
  const dateDisplay = { locale, ...display };
  // Its name differs from the header's "Sign in" link (WCAG 2.4.4: links with the same name go to the same place).
  const signIn = `/auth/login?${new URLSearchParams({ locale, returnTo: `/${locale}/my-tickets` })}`;
  const now = new Date();
  const calendars = ([
    { calendar: "gregory", name: tWelcome("gregorian") },
    { calendar: "islamic-umalqura", name: tWelcome("hijri") },
  ] as { calendar: CalendarSystem; name: string }[]).sort((a, b) => Number(b.calendar === display.calendar) - Number(a.calendar === display.calendar));
  const actions = [
    { key: "report", href: "/my-incidents/new", icon: <Wrench className="size-5" /> },
    { key: "request", href: "/catalog", icon: <LayoutGrid className="size-5" /> },
    { key: "contact", href: "/contact", icon: <MessageSquareText className="size-5" /> },
  ] as const;
  const services = (catalog?.services ?? []).slice(0, 6);

  return (
    <PortalPage testId="portal-home">
      {homes.length > 1 && <div className="flex justify-end"><HomeSwitch homes={homes} current="portal" /></div>}
      <PortalHero id="portal-heading" title={t("heading")}
        subtitle={<p lang={other} dir={getDirection(other)} className="text-lg text-ink-muted">{tOther("heading")}</p>}>
        <PortalSearch initialQuery={q} display={dateDisplay} signedIn={!!session} />
      </PortalHero>

      {outages && outages.length > 0 && <OutageNotice outages={outages} csrfToken={session?.data.csrfToken ?? null} signInHref={signIn} />}

      <PortalSection id="actions-heading" title={t("actions.heading")}>
        <ul className="grid gap-3 sm:grid-cols-3">
          {actions.map((action) => (
            <li key={action.key}>
              <LinkTile href={action.href} testId={`portal-${action.key}`} icon={action.icon}
                title={t(`actions.${action.key}`)} hint={t(`actions.${action.key}Hint`)} />
            </li>
          ))}
        </ul>
      </PortalSection>

      {session ? (
        <PortalSection id="open-heading" title={t("open.heading")} action={{ href: "/my-tickets", label: t("open.all") }}>
          {!open ? <p role="alert">{t("open.unavailable")}</p> : open.items.length === 0 ? (
            <EmptyState title={t("open.empty")} icon={<Ticket className="size-6" />} />
          ) : (
            <TicketProgressList tickets={open.items} display={dateDisplay} />
          )}
        </PortalSection>
      ) : (
        <Card>
          <section aria-labelledby="visitor-heading" className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card">
            <h2 id="visitor-heading" className="text-lg font-semibold">{t("visitor.heading")}</h2>
            <p>{t("visitor.intro")}</p>
            <p className="flex flex-wrap items-center gap-4 pt-1">
              <a href={signIn} className={buttonClass("primary")}>{t("visitor.signIn")}</a>
              {voice?.anonymousEnabled && <Link href="/track" className="font-semibold text-brand underline">{t("visitor.track")}</Link>}
            </p>
          </section>
        </Card>
      )}

      {services.length > 0 && (
        <PortalSection id="services-heading" title={t("services.heading")} action={{ href: "/catalog", label: t("services.all") }}>
          <ul className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
            {services.map((s) => (
              <li key={s.id}>
                <LinkTile href={`/catalog/${s.id}`} icon={<ServiceIconGlyph icon={s.icon} className="size-5" />}
                  title={textOf(s.name, locale)} hint={textOf(s.summary, locale) || undefined} />
              </li>
            ))}
          </ul>
        </PortalSection>
      )}

      <div className="grid gap-(--space-gap) md:grid-cols-2">
        <Card>
          <section aria-labelledby="today-heading" className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card">
            <h2 id="today-heading" className="text-lg font-semibold">{tWelcome("todayHeading")}</h2>
            <dl className="grid gap-3">
              {calendars.map(({ calendar, name }, index) => (
                <div key={calendar} className="rounded-control border border-line bg-surface-muted p-3" data-testid={index === 0 ? "today-primary" : "today-secondary"}>
                  <dt className="text-sm text-ink-muted">{name} · {index === 0 ? tWelcome("yourCalendar") : tWelcome("otherCalendar")}</dt>
                  <dd className="font-semibold">{formatLongDate(now, { locale, digits: display.digits, timeZone: display.timeZone, calendar })}</dd>
                </div>
              ))}
            </dl>
            <ul className="flex flex-wrap gap-x-6 gap-y-2">
              <li><Link href="/help" className="inline-flex items-center gap-2 font-semibold text-brand underline"><LifeBuoy aria-hidden="true" className="size-4" />{t("help")}</Link></li>
              <li><Link href="/status" className="inline-flex items-center gap-2 font-semibold text-brand underline"><Radio aria-hidden="true" className="size-4" />{t("status")}</Link></li>
            </ul>
          </section>
        </Card>
        {voice?.happiness.enabled && voice.happiness.inPortal && (
          <PortalHappiness settings={voice.happiness} csrfToken={session?.data.csrfToken ?? null} />
        )}
      </div>
    </PortalPage>
  );
}
