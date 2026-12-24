"use client";

import * as Dialog from "@radix-ui/react-dialog";
import * as Menu from "@radix-ui/react-dropdown-menu";
import { Menu as MenuIcon, Plus, Search, X } from "lucide-react";
import { useCallback, useEffect, useState, useSyncExternalStore, type ReactNode } from "react";
import { useTranslations } from "next-intl";
import { Link, usePathname, useRouter } from "@/i18n/navigation";
import type { CreateAction, NavGroup } from "@/lib/navigation";
import {
  favouritePages, navCollapsed, onShellStorage, pageTitle, recentPages, rememberPage, setNavCollapsed, toggleFavourite, type PageRef,
} from "@/lib/shell-storage";
import { ClientSwitcher } from "../clients/ClientSwitcher";
import { Breadcrumbs } from "./Breadcrumbs";
import { CommandPalette } from "./CommandPalette";
import { SideNav } from "./SideNav";

export interface ShellFrameProps {
  groups: NavGroup[];
  createActions: CreateAction[];
  /** The product name and its logos (F1). */
  product: string;
  logo: ReactNode;
  /** The signed-in person's id (favourites and recent pages are kept per person), or null. */
  personId: string | null;
  /** Top bar widgets rendered by the server: notifications, language, profile. */
  actions: ReactNode;
  /** Banners under the top bar (activation, maintenance, test installation, demo). */
  banners?: ReactNode;
  children: ReactNode;
}

const emptyPages: PageRef[] = [];

/** Favourites and recent pages from the device, re-read when they change (server render: none). */
function usePages(person: string | null, read: (person: string) => PageRef[]): PageRef[] {
  const [cache] = useState(() => new Map<string, { raw: string; value: PageRef[] }>());
  const snapshot = useCallback(() => {
    if (!person) return emptyPages;
    const value = read(person);
    const raw = JSON.stringify(value);
    const key = read.name;
    const hit = cache.get(key);
    if (hit && hit.raw === raw) return hit.value;
    cache.set(key, { raw, value });
    return value;
  }, [person, read, cache]);
  return useSyncExternalStore(onShellStorage, snapshot, () => emptyPages);
}

const topButtonLook = "items-center gap-2 rounded-control border border-line bg-surface px-2.5 py-1.5 text-sm font-semibold text-ink hover:bg-surface-muted";
const topButton = `inline-flex ${topButtonLook}`;

/**
 * The app shell (UI-1, UI redesign task U1): a slim top bar (menu on phones, product, search with
 * the command palette, Create, then notifications, language and profile), the side navigation
 * (collapsible on wide screens, a drawer on phones and in the installed app) and breadcrumbs. Uses
 * logical properties only, so Arabic mirrors everything to the right.
 */
export function ShellFrame({ groups, createActions, product, logo, personId, actions, banners, children }: ShellFrameProps) {
  const t = useTranslations("shell");
  const pathname = usePathname();
  const router = useRouter();
  const [paletteOpen, setPaletteOpen] = useState(false);
  // The drawer is open for the page it was opened on only, so moving to another page closes it.
  const [drawerOn, setDrawerOn] = useState<string | null>(null);
  const drawerOpen = drawerOn === pathname;
  const collapsed = useSyncExternalStore(onShellStorage, navCollapsed, () => false);
  const favourites = usePages(personId, favouritePages);
  const recent = usePages(personId, recentPages);

  // Ctrl+K or ⌘K opens the command palette from anywhere.
  useEffect(() => {
    function keyDown(event: KeyboardEvent) {
      if ((event.ctrlKey || event.metaKey) && !event.altKey && event.key.toLowerCase() === "k") {
        event.preventDefault();
        setPaletteOpen((open) => !open);
      }
    }
    window.addEventListener("keydown", keyDown);
    return () => window.removeEventListener("keydown", keyDown);
  }, []);

  // Recent pages: each page once its title is known.
  useEffect(() => {
    // The home page is always one click away (the product name, the navigation's first entry).
    if (!personId || pathname === "/") return;
    const timer = window.setTimeout(() => rememberPage(personId, { path: pathname, title: pageTitle(document.title, product) }), 800);
    return () => window.clearTimeout(timer);
  }, [personId, pathname, product]);

  const isFavourite = favourites.some((p) => p.path === pathname);
  const toggle = () => personId && toggleFavourite(personId, { path: pathname, title: pageTitle(document.title, product) });

  const nav = (drawer: boolean) => (
    <SideNav
      groups={groups}
      pathname={pathname}
      favourites={favourites}
      recent={recent}
      collapsed={!drawer && collapsed}
      onToggleCollapsed={drawer ? undefined : () => setNavCollapsed(!collapsed)}
      onNavigate={drawer ? () => setDrawerOn(null) : undefined}
      idPrefix={drawer ? "drawer" : "side"}
    />
  );

  return (
    <div className="flex min-h-screen flex-col">
      <header className="sticky top-0 z-30 border-b border-line bg-surface/95 backdrop-blur supports-[backdrop-filter]:bg-surface/85" data-testid="top-bar">
        <div className="flex h-14 items-center gap-1 px-2 sm:gap-2 sm:px-3 lg:px-4">
          <Dialog.Root open={drawerOpen} onOpenChange={(open) => setDrawerOn(open ? pathname : null)}>
            <Dialog.Trigger className={`${topButton} lg:hidden`} data-testid="menu-button">
              <MenuIcon aria-hidden="true" className="size-4" />
              <span className="sr-only sm:not-sr-only">{t("menu")}</span>
            </Dialog.Trigger>
            <Dialog.Portal>
              <Dialog.Overlay className="fixed inset-0 z-40 bg-black/40 lg:hidden" />
              <Dialog.Content
                className="fixed inset-y-0 start-0 z-50 flex w-[min(20rem,85vw)] flex-col bg-nav text-nav-ink shadow-raised lg:hidden"
                aria-describedby={undefined}
                data-testid="nav-drawer"
              >
                <div className="flex items-center justify-between border-b border-line/40 px-4 py-3">
                  <Dialog.Title className="font-semibold">{t("navLabel")}</Dialog.Title>
                  <Dialog.Close className="rounded-control p-1 hover:bg-nav-hover">
                    <X aria-hidden="true" className="size-5" />
                    <span className="sr-only">{t("closeMenu")}</span>
                  </Dialog.Close>
                </div>
                <div className="border-b border-line/40 p-2 sm:hidden">
                  <button
                    type="button"
                    onClick={() => { setDrawerOn(null); setPaletteOpen(true); }}
                    className="flex w-full items-center gap-2 rounded-control border border-line bg-surface px-3 py-2 text-sm text-ink-muted"
                    aria-haspopup="dialog"
                  >
                    <Search aria-hidden="true" className="size-4" />
                    <span>{t("search")}</span>
                  </button>
                </div>
                {/* Task T1: on phones the client switcher is in the drawer. */}
                <ClientSwitcher className="flex border-b border-line/40 p-2 md:hidden" testId="client-switcher-drawer" />
                <nav aria-label={t("navLabel")} className="min-h-0 flex-1">{nav(true)}</nav>
              </Dialog.Content>
            </Dialog.Portal>
          </Dialog.Root>

          {/* Task D2: the product name leads to the home page. */}
          <Link href="/" className="flex shrink-0 items-center gap-2 text-lg font-bold text-brand sm:min-w-0 sm:shrink" data-testid="product-name">
            {logo ?? (
              // Phones without a logo: the name's first letter, so the link always shows something.
              <span aria-hidden="true" className="grid size-8 shrink-0 place-items-center rounded-control bg-brand text-on-brand sm:hidden">{Array.from(product)[0]}</span>
            )}
            {/* On phones the name is read out but not shown, so the top bar fits a 320 px screen (WCAG 1.4.10). */}
            <span className="sr-only sm:not-sr-only sm:truncate">{product}</span>
          </Link>

          <button
            type="button"
            onClick={() => setPaletteOpen(true)}
            className="ms-2 hidden h-9 min-w-0 flex-1 items-center gap-2 rounded-control border border-line bg-surface-muted px-3 text-sm text-ink-muted hover:border-ink-muted sm:flex md:max-w-md"
            aria-haspopup="dialog"
            aria-keyshortcuts="Control+K Meta+K"
            data-testid="search-button"
          >
            <Search aria-hidden="true" className="size-4" />
            <span className="flex-1 truncate text-start">{t("search")}</span>
            <kbd className="hidden rounded border border-line px-1.5 text-xs md:inline" dir="ltr">Ctrl K</kbd>
          </button>
          {/* On the narrowest phones (320 px) search moves into the drawer, so the bar fits (WCAG 1.4.10). */}
          <button type="button" onClick={() => setPaletteOpen(true)} className={`${topButtonLook} hidden min-[360px]:inline-flex sm:hidden`} aria-haspopup="dialog" title={t("search")}>
            <Search aria-hidden="true" className="size-4" />
            <span className="sr-only">{t("search")}</span>
          </button>

          <div className="ms-auto flex shrink-0 items-center gap-1 sm:gap-2">
            <ClientSwitcher className="hidden md:inline-flex" />
            {createActions.length > 0 && (
              <Menu.Root>
                <Menu.Trigger className="hidden items-center gap-1.5 rounded-control bg-brand px-2 py-1.5 min-[360px]:inline-flex sm:px-3 text-sm font-semibold text-on-brand hover:brightness-110" data-testid="create-button">
                  <Plus aria-hidden="true" className="size-4" />
                  <span className="sr-only sm:not-sr-only">{t("create.label")}</span>
                </Menu.Trigger>
                <Menu.Portal>
                  <Menu.Content align="end" sideOffset={6} className="z-50 min-w-56 rounded-card border border-line bg-surface p-1 text-ink shadow-raised">
                    {createActions.map((a) => (
                      <Menu.Item
                        key={a.key}
                        onSelect={() => router.push(a.href)}
                        className="flex cursor-pointer select-none items-center gap-2 rounded-control px-3 py-2 text-sm outline-none data-[highlighted]:bg-brand-soft data-[highlighted]:text-brand"
                      >
                        {a.label}
                      </Menu.Item>
                    ))}
                  </Menu.Content>
                </Menu.Portal>
              </Menu.Root>
            )}
            {actions}
          </div>
        </div>
      </header>
      {banners}
      <div className="flex flex-1">
        <nav
          aria-label={t("navLabel")}
          className={`sticky top-14 hidden h-[calc(100vh-3.5rem)] shrink-0 border-e border-line bg-nav text-nav-ink transition-[width] duration-(--motion-duration) lg:block ${collapsed ? "w-16" : "w-64"}`}
          data-testid="side-nav"
        >
          {nav(false)}
        </nav>
        <div className="flex min-w-0 flex-1 flex-col">
          <Breadcrumbs groups={groups} pathname={pathname} favourite={personId ? isFavourite : null} onToggleFavourite={toggle} />
          {children}
        </div>
      </div>
      <CommandPalette
        open={paletteOpen}
        onOpenChange={setPaletteOpen}
        groups={groups}
        createActions={createActions}
        favourites={favourites}
        recent={recent}
        search
      />
    </div>
  );
}
