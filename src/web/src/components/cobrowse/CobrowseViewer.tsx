"use client";

import { useCallback, useEffect, useRef, useState, type KeyboardEvent, type MouseEvent } from "react";
import { useTranslations } from "next-intl";
import { Hand, LogOut, MousePointerClick, RefreshCw, Send } from "lucide-react";
import { useRouter } from "@/i18n/navigation";
import { Button } from "@/components/ui/Button";
import { controlClass } from "@/components/ui/Button.classes";
import { Badge } from "@/components/ui/Badge";
import { SectionCard } from "@/components/ui/Card";
import { useConfirm } from "@/components/ui/useConfirm";
import { ApiError, postJson, putJson } from "@/lib/client-api";
import type { CobrowseCommand, CobrowseSession, PageBatch, RelayResponse } from "@/lib/cobrowse";
import { useLive } from "@/lib/live";

type ReplayerType = import("rrweb").Replayer;

/** How often the viewer asks for new batches when the live channel says nothing. */
const pollEvery = 2000;

/**
 * The agent's side of co-browse (module 31, task S2): the requester's portal tab rebuilt from its
 * document with rrweb's replayer (no video, no scripts), live. The agent points at an element to
 * outline it on the requester's screen; with the requester's second consent, clicks and typing are
 * sent as requests the requester's page checks and carries out itself. The replay has a keyboard
 * equal: a pointer moved with the arrow keys, Enter to point at or click what is under it.
 */
export function CobrowseViewer({ initial, csrfToken }: { initial: CobrowseSession; csrfToken: string }) {
  const t = useTranslations("cobrowse.viewer");
  const router = useRouter();
  const confirm = useConfirm();
  const [session, setSession] = useState(initial);
  const [masked, setMasked] = useState(false);
  const [path, setPath] = useState<string | null>(null);
  const [status, setStatus] = useState<string>("");
  const [mode, setMode] = useState<"point" | "control">("point");
  const [selected, setSelected] = useState<number | null>(null);
  const [text, setText] = useState("");
  const [note, setNote] = useState(initial.agentNote ?? "");
  const [scale, setScale] = useState(1);
  const [cursor, setCursor] = useState({ x: 0.5, y: 0.2 });
  const stage = useRef<HTMLDivElement | null>(null);
  const replayer = useRef<ReplayerType | null>(null);
  const relay = useRef({ after: 0, loading: false, size: { width: 1280, height: 800 } });

  const refresh = useCallback(async () => {
    try {
      const response = await fetch(`/bff/api/v1/cobrowse/sessions/${initial.id}`, { headers: { Accept: "application/json" }, cache: "no-store" });
      if (response.ok) setSession((await response.json()) as CobrowseSession);
    } catch {
      // Try again with the next message.
    }
  }, [initial.id]);

  const fit = useCallback(() => {
    const box = stage.current;
    if (!box) return;
    const width = box.clientWidth;
    setScale(Math.min(1, width / relay.current.size.width));
  }, []);

  const load = useCallback(async () => {
    const current = relay.current;
    if (current.loading) return;
    current.loading = true;
    try {
      const response = await fetch(`/bff/api/v1/cobrowse/sessions/${initial.id}/events?after=${current.after}`, { headers: { Accept: "application/json" }, cache: "no-store" });
      if (!response.ok) return;
      const answer = (await response.json()) as RelayResponse<PageBatch>;
      setSession((s) => (s.state === answer.state && s.control === answer.control ? s : { ...s, state: answer.state, control: answer.control }));
      if (answer.items.length === 0) return;
      const { Replayer } = await import("rrweb");
      for (const item of answer.items) {
        current.after = Math.max(current.after, item.sequence);
        const batch = item.payload;
        if (!batch) continue;
        if (batch.masked) {
          setMasked(true);
          setPath(null);
          continue;
        }
        setMasked(false);
        if (batch.path) setPath(batch.path);
        const events = batch.events as { type: number; timestamp: number; data?: { width?: number; height?: number } }[];
        if (batch.snapshot || !replayer.current) {
          // A full snapshot starts the replay again.
          if (events.length === 0) continue;
          replayer.current?.destroy();
          stage.current!.querySelector("[data-replay]")!.replaceChildren();
          const meta = events.find((e) => e.type === 4);
          if (meta?.data?.width && meta.data.height) relay.current.size = { width: meta.data.width, height: meta.data.height };
          const player = new Replayer([], {
            root: stage.current!.querySelector<HTMLElement>("[data-replay]")!,
            liveMode: true,
            mouseTail: false,
            triggerFocus: false,
            UNSAFE_replayCanvas: false,
            showWarning: false,
          });
          // rrweb's frame has no name of its own (WCAG 4.1.2): the page names it.
          const root = stage.current!.querySelector<HTMLElement>("[data-replay]")!;
          player.iframe.setAttribute("title", root.dataset.frameTitle ?? "");
          player.startLive(events[0]!.timestamp - 500);
          replayer.current = player;
          fit();
        }
        for (const event of events) {
          if (event.type === 4 && event.data?.width && event.data.height) {
            relay.current.size = { width: event.data.width, height: event.data.height };
            fit();
          }
          replayer.current!.addEvent(event as never);
        }
      }
    } catch {
      // A failed round: the next one asks again from the same place.
    } finally {
      current.loading = false;
    }
  }, [initial.id, fit]);

  const live = useLive(csrfToken, { cobrowseChanged: () => { void refresh(); void load(); } });

  useEffect(() => {
    if (session.state !== "Active" && session.state !== "Requested") return;
    void load();
    const timer = setInterval(() => { void load(); if (session.state === "Requested") void refresh(); }, live === "live" ? pollEvery * 5 : pollEvery);
    return () => clearInterval(timer);
  }, [session.state, load, refresh, live]);

  useEffect(() => {
    // The first snapshot of a session that is already running.
    if (session.state === "Active" && !replayer.current) void command({ kind: "snapshot" });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [session.state]);

  useEffect(() => {
    window.addEventListener("resize", fit);
    return () => {
      window.removeEventListener("resize", fit);
      replayer.current?.destroy();
      replayer.current = null;
    };
  }, [fit]);

  async function command(body: CobrowseCommand) {
    try {
      await postJson(`/v1/cobrowse/sessions/${initial.id}/commands`, body, csrfToken);
      return true;
    } catch (error) {
      setStatus(error instanceof ApiError && error.code === "control-not-granted" ? t("controlNotGranted") : t("failed"));
      return false;
    }
  }

  /** The replayed element at a point of the stage (0–1 of its width and height), as rrweb's id. */
  function nodeAt(x: number, y: number): number | null {
    const document = replayer.current?.iframe.contentDocument;
    if (!document) return null;
    const node = document.elementFromPoint(x * relay.current.size.width, y * relay.current.size.height);
    if (!node) return null;
    const id = replayer.current!.getMirror().getId(node);
    return id > 0 ? id : null;
  }

  async function act(x: number, y: number) {
    setCursor({ x, y });
    const nodeId = nodeAt(x, y);
    if (mode === "control" && session.control === "Granted") {
      if (!nodeId) return;
      setSelected(nodeId);
      if (await command({ kind: "click", nodeId })) setStatus(t("clickSent"));
      return;
    }
    if (nodeId) {
      setSelected(nodeId);
      if (await command({ kind: "highlight", nodeId })) setStatus(t("highlightSent"));
    } else if (await command({ kind: "pointer", x, y })) {
      setStatus(t("pointerSent"));
    }
  }

  function onClick(event: MouseEvent<HTMLDivElement>) {
    const rect = event.currentTarget.getBoundingClientRect();
    void act((event.clientX - rect.left) / rect.width, (event.clientY - rect.top) / rect.height);
  }

  function onKeyDown(event: KeyboardEvent<HTMLDivElement>) {
    const step = event.shiftKey ? 0.1 : 0.02;
    // The arrows move the pointer as the agent sees the requester's page, whatever the reading direction.
    const moves: Record<string, [number, number]> = { ArrowUp: [0, -step], ArrowDown: [0, step], ArrowLeft: [-step, 0], ArrowRight: [step, 0] };
    if (event.key in moves) {
      event.preventDefault();
      const [dx, dy] = moves[event.key]!;
      setCursor((c) => ({ x: Math.min(1, Math.max(0, c.x + dx)), y: Math.min(1, Math.max(0, c.y + dy)) }));
    } else if (event.key === "Enter" || event.key === " ") {
      event.preventDefault();
      void act(cursor.x, cursor.y);
    }
  }

  async function askControl() {
    try {
      setSession(await postJson<CobrowseSession>(`/v1/cobrowse/sessions/${initial.id}/control`, {}, csrfToken));
      setStatus(t("controlAsked"));
    } catch {
      setStatus(t("failed"));
    }
  }

  async function type() {
    if (!selected || !text) return;
    if (await command({ kind: "type", nodeId: selected, text })) {
      setStatus(t("typeSent"));
      setText("");
    }
  }

  async function saveNote() {
    try {
      setSession(await putJson<CobrowseSession>(`/v1/cobrowse/sessions/${initial.id}/note`, { note }, csrfToken));
      setStatus(t("noteSaved"));
    } catch {
      setStatus(t("failed"));
    }
  }

  async function end() {
    if (!(await confirm({ title: t("endTitle"), description: t("endText"), confirmLabel: t("end"), danger: true }))) return;
    try {
      setSession(await postJson<CobrowseSession>(`/v1/cobrowse/sessions/${initial.id}/end`, {}, csrfToken));
      setStatus("");
      replayer.current?.destroy();
      replayer.current = null;
      router.refresh();
    } catch {
      setStatus(t("failed"));
    }
  }

  const running = session.state === "Active" || session.state === "Requested";
  const granted = session.control === "Granted";

  return (
    <div className="space-y-4" data-testid="cobrowse-viewer" data-state={session.state}>
      <SectionCard title={t("sessionTitle")}>
        <div className="flex flex-wrap items-center gap-3">
          <span data-testid="cobrowse-state"><Badge tone={session.state === "Active" ? "ok" : session.state === "Ended" ? "neutral" : "brand"}>{t(`state.${session.state}`)}</Badge></span>
          <span data-testid="cobrowse-control"><Badge tone={granted ? "warn" : "neutral"}>{t(`control.${session.control}`)}</Badge></span>
          {path && <span className="text-sm text-ink-muted">{t("onPage")} <bdi dir="ltr" className="font-mono">{path}</bdi></span>}
          <div className="ms-auto flex flex-wrap gap-2">
            {session.state === "Active" && session.control === "None" && (
              <Button variant="secondary" size="sm" onClick={() => void askControl()} data-testid="cobrowse-ask-control">
                <Hand aria-hidden="true" className="size-4" />{t("askControl")}
              </Button>
            )}
            {session.state === "Active" && (
              <Button variant="secondary" size="sm" onClick={() => void command({ kind: "snapshot" })}>
                <RefreshCw aria-hidden="true" className="size-4" />{t("reload")}
              </Button>
            )}
            {running && (
              <Button variant="danger" size="sm" onClick={() => void end()} data-testid="cobrowse-end">
                <LogOut aria-hidden="true" className="size-4" />{t("end")}
              </Button>
            )}
          </div>
        </div>
        <p role="status" aria-live="polite" className="mt-2 min-h-5 text-sm text-ink-muted" data-testid="cobrowse-status">
          {session.state === "Requested"
            ? t("waiting")
            : session.state === "Ended"
              ? [t(`ended.${session.endReason ?? "Agent"}`), status].filter(Boolean).join(" ")
              : status}
        </p>
      </SectionCard>

      {session.state === "Active" && (
        <SectionCard title={t("pageTitle")}>
          {granted && (
            <div role="radiogroup" aria-label={t("modeLabel")} className="mb-3 flex flex-wrap gap-2">
              {(["point", "control"] as const).map((m) => (
                <Button key={m} role="radio" aria-checked={mode === m} variant={mode === m ? "primary" : "secondary"} size="sm" onClick={() => setMode(m)} data-testid={`cobrowse-mode-${m}`}>
                  {m === "control" && <MousePointerClick aria-hidden="true" className="size-4" />}
                  {t(`mode.${m}`)}
                </Button>
              ))}
            </div>
          )}
          <p className="mb-2 text-sm text-ink-muted" id="cobrowse-help">{granted && mode === "control" ? t("helpControl") : t("helpPoint")}</p>
          <div ref={stage} className="relative w-full overflow-hidden rounded-control border border-line bg-surface-muted" style={{ height: `${relay.current.size.height * scale}px` }}>
            <div
              data-replay=""
              data-frame-title={t("pageTitle")}
              dir="ltr"
              className="origin-top-left"
              style={{ width: `${relay.current.size.width}px`, height: `${relay.current.size.height}px`, transform: `scale(${scale})` }}
            />
            {masked && (
              <div className="absolute inset-0 flex items-center justify-center bg-surface p-6 text-center" data-testid="cobrowse-private">
                <p className="max-w-md font-semibold">{t("privatePage")}</p>
              </div>
            )}
            {!masked && (
              <div
                role="application"
                tabIndex={0}
                aria-label={t("stageLabel")}
                aria-describedby="cobrowse-help"
                data-testid="cobrowse-stage"
                className="absolute inset-0 cursor-crosshair focus-visible:outline-4 focus-visible:outline-brand"
                onClick={onClick}
                onKeyDown={onKeyDown}
              >
                <span
                  aria-hidden="true"
                  className="pointer-events-none absolute size-4 -translate-x-1/2 -translate-y-1/2 rounded-full border-2 border-brand bg-brand-soft"
                  style={{ left: `${cursor.x * 100}%`, top: `${cursor.y * 100}%` }}
                />
              </div>
            )}
          </div>
          {granted && (
            <form className="mt-3 flex flex-wrap items-end gap-2" onSubmit={(e) => { e.preventDefault(); void type(); }}>
              <label className="flex-1 space-y-1">
                <span className="block text-sm font-semibold">{t("typeLabel")}</span>
                <input className={controlClass} value={text} maxLength={500} onChange={(e) => setText(e.target.value)} disabled={!selected} data-testid="cobrowse-type-text" />
              </label>
              <Button type="submit" variant="secondary" disabled={!selected || !text} data-testid="cobrowse-type-send">
                <Send aria-hidden="true" className="size-4" />{t("typeSend")}
              </Button>
            </form>
          )}
        </SectionCard>
      )}

      <SectionCard title={t("noteTitle")}>
        <p className="mb-2 text-sm text-ink-muted">{t("noteHelp")}</p>
        <textarea className={controlClass} rows={3} maxLength={2000} value={note} onChange={(e) => setNote(e.target.value)} aria-label={t("noteTitle")} data-testid="cobrowse-note" />
        <div className="mt-2">
          <Button variant="secondary" size="sm" onClick={() => void saveNote()} data-testid="cobrowse-note-save">{t("noteSave")}</Button>
        </div>
      </SectionCard>
    </div>
  );
}
