/**
 * Task T2: which client a signed-in person belongs to, for the look of their pages. The browser
 * fetches the links of a page ahead of time and each of those renders the page's metadata, so
 * asking the API every time would use up the person's own rate limit (600 calls a minute) while
 * they browse. Answers are kept for a minute per session; calls at the same moment share one
 * question. Only the look follows this: what a person may see is always decided by the API.
 */
const ttlMs = 60_000;
const maxEntries = 5000;

interface Known {
  value: Promise<string | null | undefined>;
  expires: number;
}

// Next.js may load this module more than once in a server; the answers are shared between them.
const shared = globalThis as unknown as { zelvoPersonClients?: Map<string, Known> };
const known = (shared.zelvoPersonClients ??= new Map<string, Known>());

/** The client of the session's person, or null. `lookup` answers undefined when the API could not say; that is not kept. */
export async function clientOfSession(sessionId: string, lookup: () => Promise<string | null | undefined>, now = Date.now()): Promise<string | null> {
  const entry = known.get(sessionId);
  if (entry && entry.expires > now) return (await entry.value) ?? null;
  const value = lookup().catch(() => undefined);
  if (known.size >= maxEntries) known.clear();
  const mine: Known = { value, expires: now + ttlMs };
  known.set(sessionId, mine);
  const client = await value;
  if (client === undefined && known.get(sessionId) === mine) known.delete(sessionId);
  return client ?? null;
}

/** Forgets cached answers (tests). */
export function forgetPersonClients(): void {
  known.clear();
}
