import type { ReactNode } from "react";
import { useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";
import type { HomeKind } from "@/lib/home";
import { formatNumber, type DateDisplayOptions } from "@/lib/format";

/**
 * The switch between the homes a person's roles allow (UI-4, decision 7): links, the current one
 * marked with `aria-current`. Not shown to people with one home only.
 */
export function HomeSwitch({ homes, current }: { homes: HomeKind[]; current: HomeKind }) {
  const t = useTranslations("home.switch");
  if (homes.length < 2) return null;
  return (
    <nav aria-label={t("label")} className="flex flex-wrap items-center gap-1 rounded-pill border border-line bg-surface p-1 text-sm shadow-card" data-testid="home-switch">
      {homes.map((home) => (
        <Link key={home} href={`/?home=${home}`} aria-current={home === current ? "page" : undefined} data-testid={`home-${home}`}
          className={`rounded-pill px-3 py-1 font-semibold ${home === current ? "bg-brand text-on-brand" : "text-ink hover:bg-surface-muted"}`}>
          {t(home)}
        </Link>
      ))}
    </nav>
  );
}

/** A figure tile: a number, what it counts, and the list behind it. "—" when the figure could not be loaded. */
export function FigureTile({ label, value, href, tone = "neutral", unit = "", display, testId }: {
  label: ReactNode;
  value: number | null;
  href: string;
  tone?: "neutral" | "warn" | "bad";
  /** What follows the figure, for example a percent sign. */
  unit?: string;
  display: DateDisplayOptions;
  testId?: string;
}) {
  const accent = tone === "bad" ? "border-s-bad" : tone === "warn" ? "border-s-warn" : "border-s-brand";
  return (
    <Link href={href} data-testid={testId}
      className={`block rounded-card border border-line border-s-4 ${accent} bg-surface p-(--space-card) text-ink shadow-card hover:bg-surface-muted focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand`}>
      <span className="block text-3xl font-bold tabular-nums">{value === null ? "—" : `${formatNumber(value, display.locale, display.digits)}${unit}`}</span>
      <span className="mt-1 block text-sm font-semibold text-ink-muted">{label}</span>
    </Link>
  );
}

/** A home section: a heading, a link to everything, and its content. */
export function HomeSection({ id, title, allHref, allLabel, children, className = "" }: {
  id: string;
  title: ReactNode;
  allHref?: string;
  allLabel?: ReactNode;
  children: ReactNode;
  className?: string;
}) {
  return (
    <section aria-labelledby={id} className={`space-y-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card ${className}`} data-testid={id}>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 id={id} className="text-lg font-semibold">{title}</h2>
        {allHref && <Link href={allHref} className="text-sm font-semibold text-brand underline-offset-4 hover:underline">{allLabel}</Link>}
      </div>
      {children}
    </section>
  );
}
