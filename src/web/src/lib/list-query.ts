/**
 * The query of a server-rendered staff list (task U2): only the keys the page knows, short
 * values only, and the addresses of the same list with one value changed (a sort header, a page
 * link, clearing the filters).
 */
export type ListQuery = Record<string, string>;

export function readListQuery(raw: Record<string, string | string[] | undefined>, keys: readonly string[], maxLength = 100): ListQuery {
  const query: ListQuery = {};
  for (const key of keys) {
    const value = raw[key];
    if (typeof value === "string" && value.length > 0 && value.length <= maxLength) query[key] = value;
  }
  return query;
}

/** The list's address with `changes` applied; undefined removes a key. Changing anything but the page goes back to page 1. */
export function listHref(basePath: string, query: ListQuery, changes: Record<string, string | undefined>): string {
  const next: ListQuery = { ...query };
  if (!("page" in changes)) delete next.page;
  for (const [key, value] of Object.entries(changes)) {
    if (value === undefined || value === "") delete next[key];
    else next[key] = value;
  }
  const search = new URLSearchParams(next).toString();
  return search ? `${basePath}?${search}` : basePath;
}

/** How many of `keys` are in use (for the filter panel's count). */
export function activeCount(query: ListQuery, keys: readonly string[]): number {
  return keys.filter((k) => query[k] !== undefined).length;
}

/** Only the keys given. */
export function pick(query: ListQuery, keys: readonly string[]): ListQuery {
  return Object.fromEntries(Object.entries(query).filter(([k]) => keys.includes(k)));
}
