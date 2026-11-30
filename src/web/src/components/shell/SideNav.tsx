"use client";

import { Clock, PanelLeftClose, PanelLeftOpen, Star } from "lucide-react";
import { useId } from "react";
import { useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";
import { entryForPath, type NavGroup } from "@/lib/navigation";
import type { PageRef } from "@/lib/shell-storage";
import { NavIconOf } from "./icons";

export interface SideNavProps {
  groups: NavGroup[];
  /** The current path below the locale. */
  pathname: string;
  favourites: PageRef[];
  recent: PageRef[];
  /** Icons only (desktop); labels stay for screen readers and as tooltips. */
  collapsed?: boolean;
  onToggleCollapsed?: () => void;
  /** Called after an entry was chosen (closes the phone drawer). */
  onNavigate?: () => void;
  /** The drawer and the desktop navigation are both labelled; ids stay unique. */
  idPrefix?: string;
}

/**
 * The side navigation (UI-1): areas with their entries, the person's favourite and recent pages,
 * the current page marked (aria-current) by more than colour (a tint or a bar and bold text).
 * Logical properties only, so Arabic mirrors it to the right.
 */
export function SideNav({ groups, pathname, favourites, recent, collapsed = false, onToggleCollapsed, onNavigate, idPrefix = "nav" }: SideNavProps) {
  const t = useTranslations("shell");
  const id = useId();
  const current = entryForPath(groups, pathname);
  const linkBase =
    "group relative flex items-center gap-3 rounded-control px-3 py-2 text-sm transition-colors duration-(--motion-duration) hover:bg-nav-hover focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-nav-ink";
  const currentClass = "bg-nav-current font-semibold text-nav-current-ink shadow-card before:absolute before:inset-y-1 before:start-0 before:w-1 before:rounded-full before:bg-nav-marker";

  const pageList = (pages: PageRef[], key: "favourites" | "recent") =>
    !collapsed && pages.length > 0 && (
      <div className="space-y-1">
        <p id={`${idPrefix}-${id}-${key}`} className="flex items-center gap-2 px-3 pt-2 text-xs font-semibold uppercase tracking-wide text-nav-ink-muted">
          {key === "favourites" ? <Star aria-hidden="true" className="size-3.5" /> : <Clock aria-hidden="true" className="size-3.5" />}
          {t(`sideNav.${key}`)}
        </p>
        <ul aria-labelledby={`${idPrefix}-${id}-${key}`} className="space-y-0.5" data-testid={`nav-${key}`}>
          {pages.slice(0, key === "recent" ? 5 : 20).map((p) => (
            <li key={p.path}>
              <Link href={p.path} onClick={onNavigate} className={`${linkBase} text-nav-ink`} aria-current={p.path === pathname ? "page" : undefined}>
                <span className="truncate">{p.title}</span>
              </Link>
            </li>
          ))}
        </ul>
      </div>
    );

  return (
    <div className="flex h-full flex-col">
      <div className="flex-1 space-y-4 overflow-y-auto px-2 py-3">
        {pageList(favourites, "favourites")}
        {groups.map((group) => (
          <div key={group.key} className="space-y-1">
            <p
              id={`${idPrefix}-${id}-${group.key}`}
              className={collapsed || group.key === "home" ? "sr-only" : "px-3 pt-2 text-xs font-semibold uppercase tracking-wide text-nav-ink-muted"}
            >
              {group.label}
            </p>
            <ul aria-labelledby={`${idPrefix}-${id}-${group.key}`} className="space-y-0.5">
              {group.entries.map((entry) => {
                const isCurrent = current?.key === entry.key;
                return (
                  <li key={entry.key}>
                    <Link
                      href={entry.href}
                      onClick={onNavigate}
                      aria-current={isCurrent ? "page" : undefined}
                      title={collapsed ? entry.label : undefined}
                      data-testid={entry.testId}
                      className={`${linkBase} ${isCurrent ? currentClass : "text-nav-ink"} ${collapsed ? "justify-center px-0" : ""}`}
                    >
                      <NavIconOf icon={entry.icon} className={`size-5 ${isCurrent ? "" : "text-nav-ink-muted group-hover:text-nav-ink"}`} />
                      <span className={collapsed ? "sr-only" : "truncate"}>{entry.label}</span>
                    </Link>
                  </li>
                );
              })}
            </ul>
          </div>
        ))}
        {pageList(recent, "recent")}
      </div>
      {onToggleCollapsed && (
        <div className="border-t border-line/40 p-2">
          <button
            type="button"
            onClick={onToggleCollapsed}
            aria-expanded={!collapsed}
            className={`${linkBase} w-full text-nav-ink ${collapsed ? "justify-center px-0" : ""}`}
            data-testid="nav-collapse"
          >
            {collapsed ? <PanelLeftOpen aria-hidden="true" className="size-5 rtl:-scale-x-100" /> : <PanelLeftClose aria-hidden="true" className="size-5 rtl:-scale-x-100" />}
            <span className={collapsed ? "sr-only" : ""}>{collapsed ? t("sideNav.expand") : t("sideNav.collapse")}</span>
          </button>
        </div>
      )}
    </div>
  );
}
