"use client";

import { ChevronRight, Star } from "lucide-react";
import { useEffect, useState } from "react";
import { useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";
import { useChosenClientName } from "../clients/ClientSwitcher";
import { trailForPath, type NavGroup } from "@/lib/navigation";

export interface BreadcrumbsProps {
  groups: NavGroup[];
  pathname: string;
  /** Whether this page is a favourite; null when favourites are not kept (visitors). */
  favourite: boolean | null;
  onToggleFavourite: () => void;
}

/**
 * Breadcrumbs (UI-1) on every page below the home: Home › area › section › the page's own heading.
 * The section is a link when the page is below it; the last crumb is the current page.
 */
export function Breadcrumbs({ groups, pathname, favourite, onToggleFavourite }: BreadcrumbsProps) {
  const t = useTranslations("shell");
  const [heading, setHeading] = useState<string | null>(null);
  const client = useChosenClientName();
  const trail = trailForPath(groups, pathname);
  const entry = trail?.entry ?? null;
  const group = trail?.group ?? null;
  const deeper = !!entry && entry.href !== pathname;

  // The page's own name: its h1, once the page has rendered (pages may change it as they load).
  useEffect(() => {
    const read = () => {
      const h1 = document.querySelector("main h1");
      setHeading(h1?.textContent?.trim().slice(0, 120) || null);
    };
    read();
    const main = document.querySelector("main");
    if (!main) return;
    const observer = new MutationObserver(read);
    observer.observe(main, { childList: true, subtree: true, characterData: true });
    return () => observer.disconnect();
  }, [pathname]);

  if (pathname === "/") return null;

  const crumbs: { label: string; href?: string }[] = [{ label: t("breadcrumbs.home"), href: "/" }];
  // Task T1: the client the lists follow, while one is chosen.
  if (client) crumbs.push({ label: client });
  if (group && group.key !== "home") crumbs.push({ label: group.label });
  // Task U4: a Settings section's category, which leads to its part of the settings index.
  if (trail?.parent) crumbs.push({ label: trail.parent.label, href: trail.parent.href });
  if (entry && entry.key !== "home") crumbs.push({ label: entry.label, href: deeper ? entry.href : undefined });
  const last = deeper || !entry ? heading : null;
  if (last && last !== entry?.label) crumbs.push({ label: last });

  return (
    <div className="flex items-center justify-between gap-2 border-b border-line bg-surface px-4 py-2 text-sm lg:px-(--space-page)">
      <nav aria-label={t("breadcrumbs.label")} className="min-w-0">
        <ol className="flex flex-wrap items-center gap-1 text-ink-muted">
          {crumbs.map((c, i) => {
            const isLast = i === crumbs.length - 1;
            return (
              <li key={`${i}-${c.label}`} className="flex min-w-0 items-center gap-1">
                {i > 0 && <ChevronRight aria-hidden="true" className="size-3.5 shrink-0 rtl:-scale-x-100" />}
                {c.href && !isLast ? (
                  <Link href={c.href} className="truncate text-brand underline-offset-4 hover:underline">{c.label}</Link>
                ) : (
                  <span className={`truncate ${isLast ? "font-semibold text-ink" : ""}`} aria-current={isLast ? "page" : undefined}>{c.label}</span>
                )}
              </li>
            );
          })}
        </ol>
      </nav>
      {favourite !== null && (
        <button
          type="button"
          onClick={onToggleFavourite}
          aria-pressed={favourite}
          className="inline-flex shrink-0 items-center gap-1 rounded-control px-2 py-1 text-ink-muted hover:bg-surface-muted hover:text-ink"
          data-testid="favourite-toggle"
        >
          <Star aria-hidden="true" className={`size-4 ${favourite ? "fill-current text-warn" : ""}`} />
          <span className="sr-only sm:not-sr-only">{t("breadcrumbs.favourite")}</span>
        </button>
      )}
    </div>
  );
}
