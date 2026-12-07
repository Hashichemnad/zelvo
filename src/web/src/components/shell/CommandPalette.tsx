"use client";

import { Command } from "cmdk";
import { Clock, Plus, Search, Star } from "lucide-react";
import { useEffect, useMemo, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import type { Locale } from "@/i18n/routing";
import { useRouter } from "@/i18n/navigation";
import { getJson } from "@/lib/client-api";
import { textOf } from "@/lib/directory";
import { allEntries, type CreateAction, type NavGroup } from "@/lib/navigation";
import type { PortalSearchResult } from "@/lib/portal";
import type { PageRef } from "@/lib/shell-storage";
import { NavIconOf } from "./icons";

/** Folds case, Arabic diacritics and letter forms, so "اداره" finds "إدارة". */
export function fold(text: string): string {
  return text
    .toLocaleLowerCase()
    .normalize("NFKD")
    .replace(/[ً-ٰٟـ̀-ͯ]/g, "")
    .replace(/[إأآٱ]/g, "ا")
    .replace(/ة/g, "ه")
    .replace(/ى/g, "ي");
}

function matches(query: string, ...texts: string[]): boolean {
  const q = fold(query.trim());
  return q === "" || texts.some((t) => fold(t).includes(q));
}

export interface CommandPaletteProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  groups: NavGroup[];
  createActions: CreateAction[];
  favourites: PageRef[];
  recent: PageRef[];
  /** Searches services, articles and the person's own tickets (GET /portal/search). */
  search: boolean;
}

/**
 * The command palette (UI-1): Ctrl+K or ⌘K anywhere, or the top bar's search box. Pages of the
 * side navigation, Create actions, favourites, recent pages, and search results as you type, all
 * reached with the arrow keys and Enter. A combobox with a listbox (cmdk, MIT) inside a modal
 * dialog that keeps focus and gives it back when it closes.
 */
export function CommandPalette({ open, onOpenChange, groups, createActions, favourites, recent, search }: CommandPaletteProps) {
  const t = useTranslations("shell.palette");
  const locale = useLocale() as Locale;
  const router = useRouter();
  const [query, setQuery] = useState("");
  const [results, setResults] = useState<PortalSearchResult | null>(null);
  const [searching, setSearching] = useState(false);

  // Search as the person types, a moment after they stop.
  useEffect(() => {
    if (!open || !search || query.trim().length < 2) {
      return;
    }
    const q = query.trim().slice(0, 200);
    let cancelled = false;
    const timer = window.setTimeout(() => {
      setSearching(true);
      getJson<PortalSearchResult>(`/v1/portal/search?${new URLSearchParams({ q })}`)
        .then((r) => !cancelled && setResults(r))
        .catch(() => !cancelled && setResults(null))
        .finally(() => !cancelled && setSearching(false));
    }, 250);
    return () => {
      cancelled = true;
      window.clearTimeout(timer);
    };
  }, [open, search, query]);

  const shownResults = query.trim().length >= 2 ? results : null;

  const pages = useMemo(
    // Task U4: Settings sections too, under their category, matched by their description and other-language name.
    () => allEntries(groups)
      .map((e) => ({ ...e, group: e.parent ? `${e.group.label} › ${e.parent.label}` : e.group.label }))
      .filter((e) => matches(query, e.label, e.group, ...(e.keywords ?? [])))
      .slice(0, query.trim() ? 40 : 60),
    [groups, query],
  );
  const creates = createActions.filter((a) => matches(query, a.label));
  const favs = favourites.filter((p) => matches(query, p.title));
  const recents = recent.filter((p) => matches(query, p.title) && !favourites.some((f) => f.path === p.path));

  function go(path: string) {
    onOpenChange(false);
    setQuery("");
    router.push(path);
  }

  const item = "flex cursor-pointer items-center gap-3 rounded-control px-3 py-2 text-ink data-[selected=true]:bg-brand-soft data-[selected=true]:text-brand";
  const heading = "[&_[cmdk-group-heading]]:px-3 [&_[cmdk-group-heading]]:pt-3 [&_[cmdk-group-heading]]:pb-1 [&_[cmdk-group-heading]]:text-xs [&_[cmdk-group-heading]]:font-semibold [&_[cmdk-group-heading]]:uppercase [&_[cmdk-group-heading]]:text-ink-muted";

  return (
    <Command.Dialog
      open={open}
      onOpenChange={(next) => {
        onOpenChange(next);
        if (!next) setQuery("");
      }}
      label={t("label")}
      shouldFilter={false}
      loop
      overlayClassName="fixed inset-0 z-40 bg-black/40"
      contentClassName="fixed inset-x-4 top-[10vh] z-50 mx-auto max-w-xl overflow-hidden rounded-card border border-line bg-surface text-ink shadow-raised"
    >
      <div className="flex items-center gap-2 border-b border-line px-3">
        <Search aria-hidden="true" className="size-5 text-ink-muted" />
        <Command.Input
          value={query}
          onValueChange={setQuery}
          placeholder={t("placeholder")}
          aria-label={t("placeholder")}
          className="h-12 w-full bg-transparent text-base outline-none placeholder:text-ink-muted"
          data-testid="palette-input"
        />
        <kbd className="hidden rounded border border-line px-1.5 text-xs text-ink-muted sm:inline" dir="ltr">Esc</kbd>
      </div>
      <Command.List className={`max-h-[60vh] overflow-y-auto p-2 ${heading}`}>
        <Command.Empty className="px-3 py-6 text-center text-ink-muted">{searching ? t("searching") : t("empty")}</Command.Empty>
        {favs.length > 0 && (
          <Command.Group heading={t("favourites")}>
            {favs.map((p) => (
              <Command.Item key={`f:${p.path}`} value={`f:${p.path}`} onSelect={() => go(p.path)} className={item}>
                <Star aria-hidden="true" className="size-4 text-ink-muted" />
                <span className="truncate">{p.title}</span>
              </Command.Item>
            ))}
          </Command.Group>
        )}
        {shownResults && (["services", "articles"] as const).map((kind) =>
          shownResults[kind].length > 0 && (
            <Command.Group key={kind} heading={t(`results.${kind}`)}>
              {shownResults[kind].slice(0, 5).map((hit) => (
                <Command.Item key={`${kind}:${hit.id}`} value={`${kind}:${hit.id}`} onSelect={() => go(hit.path)} className={item}>
                  <Search aria-hidden="true" className="size-4 text-ink-muted" />
                  <span className="truncate" dir="auto">{textOf(hit.title, locale)}</span>
                </Command.Item>
              ))}
            </Command.Group>
          ),
        )}
        {shownResults && shownResults.tickets.length > 0 && (
          <Command.Group heading={t("results.tickets")}>
            {shownResults.tickets.slice(0, 5).map((ticket) => (
              <Command.Item key={`t:${ticket.id}`} value={`t:${ticket.id}`} onSelect={() => go(ticket.path)} className={item}>
                <span className="font-mono text-sm text-ink-muted" dir="ltr">{ticket.number}</span>
                <span className="truncate" dir="auto">{ticket.title}</span>
              </Command.Item>
            ))}
          </Command.Group>
        )}
        {pages.length > 0 && (
          <Command.Group heading={t("pages")}>
            {pages.map((e) => (
              <Command.Item key={`p:${e.key}`} value={`p:${e.key}`} onSelect={() => go(e.href)} className={item}>
                <NavIconOf icon={e.icon} className="size-4 text-ink-muted" />
                <span className="truncate">{e.label}</span>
                <span className="ms-auto truncate text-xs text-ink-muted">{e.group}</span>
              </Command.Item>
            ))}
          </Command.Group>
        )}
        {creates.length > 0 && (
          <Command.Group heading={t("create")}>
            {creates.map((a) => (
              <Command.Item key={`c:${a.key}`} value={`c:${a.key}`} onSelect={() => go(a.href)} className={item}>
                <Plus aria-hidden="true" className="size-4 text-ink-muted" />
                <span className="truncate">{a.label}</span>
              </Command.Item>
            ))}
          </Command.Group>
        )}
        {recents.length > 0 && (
          <Command.Group heading={t("recent")}>
            {recents.map((p) => (
              <Command.Item key={`r:${p.path}`} value={`r:${p.path}`} onSelect={() => go(p.path)} className={item}>
                <Clock aria-hidden="true" className="size-4 text-ink-muted" />
                <span className="truncate">{p.title}</span>
              </Command.Item>
            ))}
          </Command.Group>
        )}
      </Command.List>
    </Command.Dialog>
  );
}
