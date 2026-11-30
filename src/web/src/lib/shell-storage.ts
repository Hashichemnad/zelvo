/**
 * Device-only conveniences of the app shell (UI-1, decision 5 of the UI redesign plan): the side
 * navigation's collapsed state, and each person's favourite and recent pages. Kept in the browser
 * per person (never sent anywhere); every read and write survives a browser that refuses storage.
 */

export interface PageRef {
  /** Path below the locale, for example `/incidents/0191…`. */
  path: string;
  /** The page's title when it was saved. */
  title: string;
}

const maxRecent = 8;
const maxFavourites = 20;
const changeEvent = "zelvo-shell-storage";

function read<T>(key: string, fallback: T): T {
  try {
    const value = window.localStorage.getItem(key);
    return value === null ? fallback : (JSON.parse(value) as T);
  } catch {
    return fallback;
  }
}

function write(key: string, value: unknown): void {
  try {
    window.localStorage.setItem(key, JSON.stringify(value));
  } catch {
    // Storage refused (private window, blocked site data): the convenience is simply not kept.
  }
  try {
    window.dispatchEvent(new CustomEvent(changeEvent, { detail: key }));
  } catch {
    // No window events (tests).
  }
}

function pages(value: unknown): PageRef[] {
  return Array.isArray(value)
    ? value.filter((p): p is PageRef => typeof p?.path === "string" && p.path.startsWith("/") && !p.path.startsWith("//") && typeof p?.title === "string").map((p) => ({ path: p.path.slice(0, 500), title: p.title.slice(0, 200) }))
    : [];
}

const key = (kind: "recent" | "favourites", person: string) => `zelvo.shell.${kind}.${person}`;

export function recentPages(person: string): PageRef[] {
  return pages(read(key("recent", person), []));
}

export function rememberPage(person: string, page: PageRef): void {
  if (!page.title.trim()) return;
  const list = [page, ...recentPages(person).filter((p) => p.path !== page.path)].slice(0, maxRecent);
  write(key("recent", person), list);
}

export function favouritePages(person: string): PageRef[] {
  return pages(read(key("favourites", person), []));
}

export function isFavourite(person: string, path: string): boolean {
  return favouritePages(person).some((p) => p.path === path);
}

/** Adds the page, or removes it when it is a favourite already; answers whether it is one now. */
export function toggleFavourite(person: string, page: PageRef): boolean {
  const list = favouritePages(person);
  if (list.some((p) => p.path === page.path)) {
    write(key("favourites", person), list.filter((p) => p.path !== page.path));
    return false;
  }
  write(key("favourites", person), [...list, page].slice(-maxFavourites));
  return true;
}

export function navCollapsed(): boolean {
  return read<unknown>("zelvo.shell.collapsed", false) === true;
}

export function setNavCollapsed(collapsed: boolean): void {
  write("zelvo.shell.collapsed", collapsed);
}

/** Calls `listener` whenever the shell's stored values change in this tab. */
export function onShellStorage(listener: () => void): () => void {
  window.addEventListener(changeEvent, listener);
  window.addEventListener("storage", listener);
  return () => {
    window.removeEventListener(changeEvent, listener);
    window.removeEventListener("storage", listener);
  };
}

/** A page's title without the product name the layout appends (`Incidents · Service desk`). */
export function pageTitle(documentTitle: string, product: string): string {
  const suffix = ` · ${product}`;
  return documentTitle.endsWith(suffix) ? documentTitle.slice(0, -suffix.length) : documentTitle;
}

/**
 * Columns a person hid in a list (task U2, "column choice on the device"), per table name. Only
 * column keys are kept, at most 30 of 40 characters each.
 */
export function hiddenColumns(table: string): string[] {
  const value = read<unknown>(`zelvo.columns.${table}`, []);
  return Array.isArray(value) ? value.filter((v): v is string => typeof v === "string" && /^[a-zA-Z0-9_-]{1,40}$/.test(v)).slice(0, 30) : [];
}

export function setHiddenColumns(table: string, keys: string[]): void {
  write(`zelvo.columns.${table}`, keys.slice(0, 30));
}
