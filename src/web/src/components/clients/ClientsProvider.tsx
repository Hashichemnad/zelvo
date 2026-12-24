"use client";

import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { useRouter } from "@/i18n/navigation";
import { getJson } from "@/lib/client-api";
import { clientCookieName, isClientChoice, ownClient, type ClientAssignment, type ClientKind, type ServedClient } from "@/lib/clients";

interface ClientsValue {
  /** The clients the person serves; empty for requesters and organisations without clients. */
  clients: ServedClient[];
  /** The switcher's choice: a client's id, `own`, or null for every client. */
  choice: string | null;
  choose: (choice: string | null) => void;
  permissions: readonly string[];
  csrfToken: string | null;
  /** Whose a record is: undefined until known. */
  assignment: (kind: ClientKind, id: string) => ClientAssignment | undefined;
  /** Asks for a record's client; requests of one page load go out together. */
  ask: (kind: ClientKind, id: string) => void;
  remember: (kind: ClientKind, value: ClientAssignment) => void;
}

const none: ClientsValue = {
  clients: [], choice: null, choose: () => {}, permissions: [], csrfToken: null, assignment: () => undefined, ask: () => {}, remember: () => {},
};
const ClientsContext = createContext<ClientsValue>(none);

/** The clients served, the switcher's choice and whose each shown record is (task T1). */
export function useClients(): ClientsValue {
  return useContext(ClientsContext);
}

export function ClientsProvider({ clients, choice, permissions, csrfToken, children }: {
  clients: ServedClient[];
  /** The cookie's value as the server read it. */
  choice: string | null;
  permissions: readonly string[];
  csrfToken: string | null;
  children: ReactNode;
}) {
  const router = useRouter();
  const [known, setKnown] = useState<ReadonlyMap<string, ClientAssignment>>(new Map());
  const waiting = useRef(new Map<ClientKind, Set<string>>());
  const asked = useRef(new Set<string>());
  const timer = useRef<number | null>(null);

  const choose = useCallback((next: string | null) => {
    // A session cookie: the choice lasts until the browser closes or the person signs out.
    document.cookie = next ? `${clientCookieName}=${next}; path=/; samesite=lax` : `${clientCookieName}=; path=/; max-age=0; samesite=lax`;
    router.refresh();
  }, [router]);

  // A client that is no longer served (or another person's choice) must not leave every list empty.
  const valid = choice !== null && isClientChoice(choice) && (choice === ownClient ? clients.length > 0 : clients.some((c) => c.id === choice));
  useEffect(() => {
    if (choice !== null && !valid) choose(null);
  }, [choice, valid, choose]);

  const send = useCallback(async () => {
    timer.current = null;
    const batches = [...waiting.current.entries()];
    waiting.current = new Map();
    for (const [kind, ids] of batches) {
      const all = [...ids];
      for (let i = 0; i < all.length; i += 100) {
        try {
          const rows = await getJson<ClientAssignment[]>(`/v1/client-assignments/${kind}?ids=${all.slice(i, i + 100).join(",")}`);
          setKnown((before) => new Map([...before, ...rows.map((r) => [`${kind}:${r.id}`, r] as const)]));
        } catch {
          // The chip stays away; the record itself is shown as before.
        }
      }
    }
  }, []);

  const active = clients.length > 0;
  const ask = useCallback((kind: ClientKind, id: string) => {
    const key = `${kind}:${id}`;
    if (!active || asked.current.has(key)) return;
    asked.current.add(key);
    const ids = waiting.current.get(kind) ?? new Set<string>();
    ids.add(id);
    waiting.current.set(kind, ids);
    timer.current ??= window.setTimeout(() => void send(), 20);
  }, [active, send]);

  const remember = useCallback((kind: ClientKind, value: ClientAssignment) => {
    setKnown((before) => new Map(before).set(`${kind}:${value.id}`, value));
  }, []);

  const value = useMemo<ClientsValue>(() => ({
    clients, choice: valid ? choice : null, choose, permissions, csrfToken,
    assignment: (kind, id) => known.get(`${kind}:${id}`), ask, remember,
  }), [clients, choice, valid, choose, permissions, csrfToken, known, ask, remember]);
  return <ClientsContext.Provider value={value}>{children}</ClientsContext.Provider>;
}
