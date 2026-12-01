import type { ReactNode } from "react";
import { ChevronRight } from "lucide-react";
import { Link } from "@/i18n/navigation";

/**
 * Patterns of the portal and the requester's pages (UI-2, UI-4, UI redesign task U3), all from the
 * theme's tokens: a hero for the search-first home, link tiles, sections with a heading and a
 * "see all" link, and the two-column page with a side panel.
 */

/** The home's hero: a brand-tinted card with the page's heading and its search. */
export function PortalHero({ id, title, subtitle, children }: { id: string; title: ReactNode; subtitle?: ReactNode; children: ReactNode }) {
  return (
    <section aria-labelledby={id} className="relative overflow-hidden rounded-card border border-line bg-brand-soft px-4 py-8 shadow-card sm:px-8 sm:py-10" data-testid="portal-hero">
      <div className="mx-auto max-w-3xl space-y-4">
        <h1 id={id} className="text-3xl font-bold text-ink md:text-4xl">{title}</h1>
        {subtitle}
        {children}
      </div>
    </section>
  );
}

/** A section of a portal page: an h2, an optional link at the inline end, then its content. */
export function PortalSection({ id, title, action, children, className = "" }: { id: string; title: ReactNode; action?: { href: string; label: ReactNode }; children: ReactNode; className?: string }) {
  return (
    <section aria-labelledby={id} className={`space-y-3 ${className}`}>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 id={id} className="text-xl font-bold text-ink">{title}</h2>
        {action && (
          <Link href={action.href} className="inline-flex items-center gap-1 font-semibold text-brand underline-offset-4 hover:underline">
            {action.label}
            <ChevronRight aria-hidden="true" className="size-4 rtl:-scale-x-100" />
          </Link>
        )}
      </div>
      {children}
    </section>
  );
}

/** A tile that is one link: an icon in a tinted circle, a title and a hint. The whole tile is the target. */
export function LinkTile({ href, icon, title, hint, testId, external = false }: { href: string; icon: ReactNode; title: ReactNode; hint?: ReactNode; testId?: string; external?: boolean }) {
  const className = "group flex h-full min-h-20 items-start gap-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card transition duration-(--motion-duration) hover:border-brand hover:shadow-raised focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand";
  const body = (
    <>
      <span aria-hidden="true" className="grid size-11 shrink-0 place-items-center rounded-pill bg-brand-soft text-brand">{icon}</span>
      <span className="min-w-0">
        <span className="block font-semibold text-brand group-hover:underline" dir="auto">{title}</span>
        {hint && <span className="block text-sm text-ink-muted" dir="auto">{hint}</span>}
      </span>
    </>
  );
  return external
    ? <a href={href} className={className} data-testid={testId}>{body}</a>
    : <Link href={href} className={className} data-testid={testId}>{body}</Link>;
}

/** A page with its main content and a side panel (the service, the help links), stacked on phones. */
export function WithSidePanel({ children, aside, asideLabel }: { children: ReactNode; aside: ReactNode; asideLabel?: string }) {
  return (
    <div className="grid gap-(--space-gap) lg:grid-cols-[minmax(0,1fr)_20rem]">
      <div className="min-w-0 space-y-(--space-gap)">{children}</div>
      <aside aria-label={asideLabel} className="min-w-0 space-y-(--space-gap)">{aside}</aside>
    </div>
  );
}

/** The rhythm of a requester page; `narrow` for forms and reading (about 48 rem). */
export function PortalPage({ children, narrow = false, testId }: { children: ReactNode; narrow?: boolean; testId?: string }) {
  return <div className={`w-full space-y-(--space-gap) ${narrow ? "mx-auto max-w-3xl" : ""}`} data-testid={testId}>{children}</div>;
}

/**
 * The requester's view of one of their tickets (incident, request, message): a back link, then a
 * summary card with the number, the title (the page's h1), chips such as the state, and actions.
 */
export function RecordHeader({ id, backHref, backLabel, number, title, meta, actions }: {
  id: string; backHref: string; backLabel: ReactNode; number: string; title: string; meta?: ReactNode; actions?: ReactNode;
}) {
  return (
    <div className="space-y-3">
      <Link href={backHref} className="inline-flex items-center gap-1 text-sm font-semibold text-brand underline-offset-4 hover:underline">
        <ChevronRight aria-hidden="true" className="size-4 rotate-180 rtl:rotate-0" />{backLabel}
      </Link>
      <header className="flex flex-wrap items-start justify-between gap-4 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card" data-testid="record-header">
        <div className="min-w-0 space-y-1">
          <p className="font-mono text-sm text-ink-muted" dir="ltr">{number}</p>
          <h1 id={id} className="text-2xl font-bold text-ink md:text-3xl" dir="auto">{title}</h1>
          {meta && <div className="flex flex-wrap items-center gap-2 pt-1">{meta}</div>}
        </div>
        {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
      </header>
    </div>
  );
}

/** A section of a record page on a card, with an h2. */
export function RecordSection({ id, title, children, testId }: { id: string; title: ReactNode; children: ReactNode; testId?: string }) {
  return (
    <section aria-labelledby={id} className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card" data-testid={testId}>
      <h2 id={id} className="text-lg font-bold">{title}</h2>
      {children}
    </section>
  );
}
