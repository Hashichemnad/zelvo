"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslations } from "next-intl";
import { Eye, MousePointerClick, X } from "lucide-react";
import { usePathname } from "@/i18n/navigation";
import { Button } from "@/components/ui/Button";
import { Dialog } from "@/components/ui/Dialog";
import { ApiError, postJson, putJson } from "@/lib/client-api";
import {
  clickRefusal, isPrivatePath, maskInput, maskSelector, splitBatches, typeInto, typeRefusal,
  type CobrowseCommand, type CobrowseSession, type RelayResponse,
} from "@/lib/cobrowse";
import { useLive } from "@/lib/live";

type Recorder = typeof import("rrweb").record;

/** How often the requester's page sends what changed, and asks for the agent's commands while nothing changes. */
const flushEvery = 500;
const commandsEvery = 3000;
/** How often the page looks for a request when the live channel is not connected. */
const lookEvery = 30000;
/** The session this tab agreed to share: only that tab is mirrored and shows the bar ("this tab only"). */
const tabKey = "zelvo.cobrowse.session";

function sharedByThisTab(id: string): boolean {
  try {
    return window.sessionStorage.getItem(tabKey) === id;
  } catch {
    return false;
  }
}

function rememberThisTab(id: string | null) {
  try {
    if (id) window.sessionStorage.setItem(tabKey, id);
    else window.sessionStorage.removeItem(tabKey);
  } catch {
    // Storage refused: the session then has no tab to mirror, and the agent sees nothing.
  }
}

/**
 * The requester's side of co-browse (module 31, task S2), on every page of a signed-in person with
 * module 31: asks before anything is shared (who is asking, what they will see), mirrors only this
 * portal tab as its document with rrweb while the session runs (masked parts replaced in the browser,
 * private pages not sent at all), keeps "Stop" always visible, asks a second time before the agent
 * may click or type, and carries out the agent's commands itself after checking each one.
 */
export function CobrowseHost({ csrfToken }: { csrfToken: string }) {
  const t = useTranslations("cobrowse.host");
  const pathname = usePathname();
  const [session, setSession] = useState<CobrowseSession | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const refresh = useCallback(async () => {
    try {
      const response = await fetch("/bff/api/v1/me/cobrowse", { headers: { Accept: "application/json" }, cache: "no-store" });
      if (response.status === 204 || !response.ok) {
        setSession(null);
        return;
      }
      setSession((await response.json()) as CobrowseSession);
    } catch {
      // Offline: look again later.
    }
  }, []);

  // Live messages also say that the agent sent commands.
  const [tick, setTick] = useState(0);
  const live = useLive(csrfToken, { cobrowseChanged: () => { void refresh(); setTick((n) => n + 1); } });

  // Look once when the page opens; live messages say when something changes. While the live channel is
  // down, look every 30 s, and once more when it comes back, as a request may have come meanwhile. Not
  // again when it first connects: each look counts against the person's API limit on every page.
  useEffect(() => {
    const first = setTimeout(() => void refresh(), 0);
    return () => clearTimeout(first);
  }, [refresh]);
  const wasOffline = useRef(false);
  useEffect(() => {
    if (live === "live") {
      if (!wasOffline.current) return;
      wasOffline.current = false;
      const again = setTimeout(() => void refresh(), 0);
      return () => clearTimeout(again);
    }
    if (live !== "offline") return;
    wasOffline.current = true;
    const timer = setInterval(() => void refresh(), lookEvery);
    return () => clearInterval(timer);
  }, [refresh, live]);

  async function act(path: string, body: unknown, method: "post" | "put" = "post") {
    setBusy(true);
    try {
      const next = method === "put"
        ? await putJson<CobrowseSession>(`/v1/me/cobrowse/${session!.id}${path}`, body, csrfToken)
        : await postJson<CobrowseSession>(`/v1/me/cobrowse/${session!.id}${path}`, body, csrfToken);
      if (path === "/accept" && next.state === "Active") rememberThisTab(next.id);
      if (next.state === "Ended") rememberThisTab(null);
      setSession(next.state === "Ended" ? null : next);
    } catch (error) {
      if (error instanceof ApiError && error.status === 404) setSession(null);
    } finally {
      setBusy(false);
    }
  }

  const agent = session?.agentName ?? t("someone");
  // Other tabs of the same person neither mirror themselves nor show the bar.
  const active = session?.state === "Active" && sharedByThisTab(session.id) ? session : null;

  return (
    <>
      <Dialog
        open={session?.state === "Requested"}
        onOpenChange={(open) => { if (!open && !busy) void act("/decline", {}); }}
        title={t("consentTitle", { agent })}
        description={t("consentText")}
        footer={(
          <>
            <Button variant="secondary" onClick={() => void act("/decline", {})} disabled={busy} data-testid="cobrowse-decline">{t("decline")}</Button>
            <Button onClick={() => void act("/accept", {})} disabled={busy} data-testid="cobrowse-accept">{t("accept")}</Button>
          </>
        )}
      >
        <ul className="list-disc space-y-1 ps-5 text-sm">
          <li>{t("seesThisTab")}</li>
          <li>{t("hidden")}</li>
          <li>{t("noRecording")}</li>
          <li>{t("stopAnyTime")}</li>
        </ul>
      </Dialog>

      <Dialog
        open={active?.control === "Requested"}
        onOpenChange={(open) => { if (!open && !busy) void act("/control", { granted: false }, "put"); }}
        title={t("controlTitle", { agent })}
        description={t("controlText")}
        footer={(
          <>
            <Button variant="secondary" onClick={() => void act("/control", { granted: false }, "put")} disabled={busy} data-testid="cobrowse-control-refuse">{t("controlRefuse")}</Button>
            <Button onClick={() => void act("/control", { granted: true }, "put")} disabled={busy} data-testid="cobrowse-control-allow">{t("controlAllow")}</Button>
          </>
        )}
      />

      {active && (
        <>
          <Mirror
            session={active}
            csrfToken={csrfToken}
            pathname={pathname}
            onNotice={setNotice}
            onEnded={() => { rememberThisTab(null); setSession(null); }}
            tick={tick}
          />
          <div
            role="region"
            aria-label={t("barLabel")}
            data-cobrowse="mask"
            data-testid="cobrowse-bar"
            className="fixed inset-x-0 bottom-0 z-50 border-t border-line bg-surface px-4 py-3 text-ink shadow-raised"
          >
            <div className="mx-auto flex max-w-6xl flex-wrap items-center gap-3">
              <Eye aria-hidden="true" className="size-5 text-brand" />
              <p className="flex-1 font-semibold">
                {active.control === "Granted" ? t("controlling", { agent }) : t("viewing", { agent })}
                {isPrivatePath(pathname) && <span className="ms-2 font-normal text-ink-muted">{t("privatePage")}</span>}
              </p>
              <p role="status" aria-live="polite" className="text-sm text-ink-muted">{notice ?? ""}</p>
              {active.control === "Granted" && (
                <Button variant="secondary" size="sm" onClick={() => void act("/control", { granted: false }, "put")} disabled={busy} data-testid="cobrowse-control-withdraw">
                  <MousePointerClick aria-hidden="true" className="size-4" />
                  {t("controlWithdraw")}
                </Button>
              )}
              <Button variant="danger" size="sm" onClick={() => void act("/end", { leftPortal: false })} disabled={busy} data-testid="cobrowse-stop">
                <X aria-hidden="true" className="size-4" />
                {t("stop")}
              </Button>
            </div>
          </div>
        </>
      )}
    </>
  );
}

/**
 * Mirrors this tab while the session runs: rrweb's events in batches, a full snapshot first and
 * whenever the agent asks for one; private pages send only that they are private.
 */
function Mirror({ session, csrfToken, pathname, onNotice, onEnded, tick }: {
  session: CobrowseSession;
  csrfToken: string;
  pathname: string;
  onNotice: (text: string | null) => void;
  onEnded: () => void;
  /** Changes when the live channel says something changed. */
  tick: number;
}) {
  const t = useTranslations("cobrowse.host");
  const granted = session.control === "Granted";
  const state = useRef({ granted, pathname, after: 0, buffer: [] as { type: number }[], sending: false, privateSent: false });
  const recorder = useRef<Recorder | null>(null);
  const stop = useRef<(() => void) | null>(null);
  const overlay = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    state.current.granted = granted;
  }, [granted]);

  function element(nodeId: number | null | undefined): Element | null {
    if (!nodeId || !recorder.current) return null;
    const node = recorder.current.mirror.getNode(nodeId);
    return node instanceof Element ? node : node?.parentElement ?? null;
  }

  function outline(target: Element | null, pointer?: { x: number; y: number }) {
    const box = overlay.current;
    if (!box) return;
    if (target) {
      target.scrollIntoView({ block: "nearest", behavior: "smooth" });
      const rect = target.getBoundingClientRect();
      Object.assign(box.style, { display: "block", left: `${rect.left - 4}px`, top: `${rect.top - 4}px`, width: `${rect.width + 8}px`, height: `${rect.height + 8}px`, borderRadius: "6px" });
    } else if (pointer) {
      Object.assign(box.style, { display: "block", left: `${pointer.x - 10}px`, top: `${pointer.y - 10}px`, width: "20px", height: "20px", borderRadius: "9999px" });
    }
    window.clearTimeout(Number(box.dataset.timer));
    box.dataset.timer = String(window.setTimeout(() => { box.style.display = "none"; }, 3000));
  }

  function run(command: CobrowseCommand) {
    const current = state.current;
    const path = window.location.pathname;
    switch (command.kind) {
      case "snapshot":
        if (!isPrivatePath(path)) recorder.current?.takeFullSnapshot(true);
        return;
      case "highlight": {
        const target = element(command.nodeId);
        if (target && !isPrivatePath(path)) {
          outline(target);
          onNotice(t("highlighted"));
        }
        return;
      }
      case "pointer":
        if (command.x != null && command.y != null) outline(null, { x: command.x * window.innerWidth, y: command.y * window.innerHeight });
        return;
      case "scroll":
        if (current.granted && command.y != null && !isPrivatePath(path)) {
          window.scrollTo({ top: command.y * Math.max(0, document.documentElement.scrollHeight - window.innerHeight) });
        }
        return;
      case "click": {
        const target = element(command.nodeId);
        const refused = clickRefusal(target, current.granted, path, window.location.origin);
        if (refused) {
          onNotice(t(`refused.${refused}`));
          return;
        }
        outline(target);
        (target as HTMLElement).click();
        onNotice(t("clicked"));
        return;
      }
      case "type": {
        const target = element(command.nodeId);
        const refused = typeRefusal(target, current.granted, path);
        if (refused) {
          onNotice(t(`refused.${refused}`));
          return;
        }
        (target as HTMLInputElement | HTMLTextAreaElement).focus();
        typeInto(target as HTMLInputElement | HTMLTextAreaElement, command.text ?? "");
        onNotice(t("typed"));
        return;
      }
    }
  }

  const send = useCallback(async (body: { events: unknown[]; path: string; masked: boolean; snapshot: boolean } | null) => {
    const current = state.current;
    if (current.sending) return;
    current.sending = true;
    try {
      const url = `/bff/api/v1/me/cobrowse/${session.id}/${body ? "events" : "commands"}?after=${current.after}`;
      const response = await fetch(url, {
        method: body ? "POST" : "GET",
        headers: { Accept: "application/json", ...(body ? { "Content-Type": "application/json", "X-CSRF-Token": csrfToken } : {}) },
        body: body ? JSON.stringify(body) : undefined,
        cache: "no-store",
      });
      if (response.status === 404) {
        onEnded();
        return;
      }
      if (!response.ok) return;
      const answer = (await response.json()) as RelayResponse<CobrowseCommand>;
      if (answer.state === "Ended") {
        onEnded();
        return;
      }
      for (const item of answer.items) {
        current.after = Math.max(current.after, item.sequence);
        if (item.payload) run(item.payload);
      }
    } catch {
      // Offline for a moment: the next round sends again.
    } finally {
      current.sending = false;
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [session.id, csrfToken, onEnded]);

  const flush = useCallback(async () => {
    const current = state.current;
    if (current.sending) return;
    const path = window.location.pathname;
    if (isPrivatePath(path)) {
      if (!current.privateSent) {
        current.privateSent = true;
        current.buffer = [];
        await send({ events: [], path: "/", masked: true, snapshot: false });
      }
      return;
    }
    if (current.buffer.length === 0) return;
    const [first, ...rest] = splitBatches(current.buffer);
    current.buffer = rest.flatMap((b) => b.events);
    await send({ events: first!.events, path, masked: false, snapshot: first!.snapshot });
  }, [send]);

  // Recording: starts on public pages, stops on private ones; a new full snapshot when it starts again.
  useEffect(() => {
    state.current.pathname = pathname;
    if (isPrivatePath(pathname)) {
      stop.current?.();
      stop.current = null;
      void flush();
      return;
    }
    state.current.privateSent = false;
    if (stop.current) return;
    let cancelled = false;
    void import("rrweb").then(({ record }) => {
      if (cancelled) return;
      recorder.current = record;
      stop.current = record({
        emit: (event) => { state.current.buffer.push(event as { type: number }); },
        // Every input passes through maskInput; only masked fields are replaced with asterisks.
        maskAllInputs: true,
        maskInputFn: maskInput,
        maskTextSelector: maskSelector,
        blockSelector: '[data-cobrowse="block"]',
        recordCanvas: false,
        collectFonts: false,
        inlineImages: false,
        sampling: { mousemove: 100, scroll: 150, input: "last" },
      }) ?? null;
    });
    return () => { cancelled = true; };
  }, [pathname, flush]);

  useEffect(() => () => { stop.current?.(); stop.current = null; }, []);

  useEffect(() => {
    const flushTimer = setInterval(() => void flush(), flushEvery);
    const commandTimer = setInterval(() => { if (!state.current.sending && state.current.buffer.length === 0) void send(null); }, commandsEvery);
    return () => {
      clearInterval(flushTimer);
      clearInterval(commandTimer);
    };
  }, [flush, send]);

  useEffect(() => {
    if (tick > 0 && !state.current.sending) void send(null);
  }, [tick, send]);

  // Leaving the portal (a link to another site, closing or reloading the tab) ends the session.
  useEffect(() => {
    const end = () => {
      void fetch(`/bff/api/v1/me/cobrowse/${session.id}/end`, {
        method: "POST",
        keepalive: true,
        headers: { "Content-Type": "application/json", Accept: "application/json", "X-CSRF-Token": csrfToken },
        body: JSON.stringify({ leftPortal: true }),
      }).catch(() => {});
    };
    window.addEventListener("pagehide", end);
    return () => window.removeEventListener("pagehide", end);
  }, [session.id, csrfToken]);

  // The agent's highlight, shown to the requester; never sent back (masked, and rrweb ignores it as blocked).
  return (
    <div
      ref={overlay}
      aria-hidden="true"
      data-cobrowse="block"
      data-testid="cobrowse-highlight"
      className="pointer-events-none fixed z-50 hidden border-4 border-brand"
      style={{ display: "none" }}
    />
  );
}

