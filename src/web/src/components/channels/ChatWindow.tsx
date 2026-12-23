"use client";

import { useCallback, useEffect, useId, useRef, useState, type FormEvent } from "react";
import { useTranslations } from "next-intl";
import { usePolling } from "@/lib/use-polling";
import { PrivacyNoticeCheckbox, usePrivacyNoticePublished } from "@/components/privacy/PrivacyNoticeCheckbox";
import { CameraButtons } from "@/components/pwa/CameraButtons";
import { ScreenRecorder } from "@/components/recording/ScreenRecorder";
import type { RecordingOptions } from "@/lib/recording";
import { mergeMessages, textIn, type ChatFile, type ChatMessage, type PublicChatWidget, type VisitorChat } from "@/lib/channels";
import { MessagesSquare } from "lucide-react";

type Stage = "start" | "offline" | "left" | "chat";

/** The first stage: a chat can start while someone is online or the virtual agent answers (task E5). */
const firstStage = (widget: PublicChatWidget): Stage => (widget.online || widget.virtualAgent ? "start" : "offline");

interface Stored {
  sessionId: string;
  token: string | null;
}

const storageKey = (widgetId: string) => `zelvo-chat:${widgetId}`;

function readStored(widgetId: string): Stored | null {
  try {
    const raw = sessionStorage.getItem(storageKey(widgetId));
    return raw ? (JSON.parse(raw) as Stored) : null;
  } catch {
    return null;
  }
}

function writeStored(widgetId: string, value: Stored | null) {
  try {
    if (value) sessionStorage.setItem(storageKey(widgetId), JSON.stringify(value));
    else sessionStorage.removeItem(storageKey(widgetId));
  } catch {
    // Storage may be blocked (third-party frames): the chat lasts for this page only.
  }
}

/**
 * A visitor's live chat window (task E2): on the portal for signed-in people (no details asked)
 * and in the widget frame of other websites, where visitors give their name and email first. With
 * nobody online, visitors leave a message, which becomes a ticket. Task E5: when the widget's
 * virtual agent is on, it answers first from the knowledge base (with the articles it used) and
 * hands over to a person on request; with nobody online the conversation can be left as a message.
 * Task V1: answers cite the services whose cards and FAQs they used, and visitors send files and
 * photos from the device's camera (J1), checked and scanned like any other upload.
 */
export function ChatWindow({
  widget,
  locale,
  signedIn,
  csrfToken,
  origin,
  onClose,
}: {
  widget: PublicChatWidget;
  locale: string;
  /** Signed in on the portal: the session's account is the visitor. */
  signedIn: boolean;
  csrfToken?: string | null;
  /** The embedding website's origin (widget frame only). */
  origin?: string | null;
  onClose?: () => void;
}) {
  const t = useTranslations("channels.chat");
  const id = useId();
  const [stage, setStage] = useState<Stage>(firstStage(widget));
  const [offlineHandover, setOfflineHandover] = useState(false);
  const [name, setName] = useState("");
  const [email, setEmail] = useState("");
  const [text, setText] = useState("");
  const [session, setSession] = useState<Stored | null>(null);
  const [chat, setChat] = useState<VisitorChat | null>(null);
  const [messages, setMessages] = useState<ChatMessage[]>([]);
  const [ticketNumber, setTicketNumber] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const list = useRef<HTMLOListElement>(null);
  const filePicker = useRef<HTMLInputElement>(null);
  // Task S1: "Record my screen" in the chat (module 31); null while off or not licensed.
  const [recording, setRecording] = useState<RecordingOptions | null>(null);
  const chatting = stage === "chat";
  useEffect(() => {
    if (!chatting) return;
    let cancelled = false;
    fetch("/bff/api/v1/recording", { headers: { Accept: "application/json" }, cache: "no-store" })
      .then((response) => (response.ok ? (response.json() as Promise<RecordingOptions>) : null))
      .then((options) => {
        if (!cancelled) setRecording(options);
      })
      .catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [chatting]);
  // Task F5: visitors accept the privacy notice (when one is published) before they chat or leave a message.
  const noticePublished = usePrivacyNoticePublished(!signedIn);
  const [noticeAccepted, setNoticeAccepted] = useState(false);
  const noticeField = !signedIn && noticePublished ? { privacyNoticeAccepted: noticeAccepted } : {};

  const headers = useCallback(
    (stored: Stored | null): Record<string, string> => {
      const result: Record<string, string> = { "Content-Type": "application/json", Accept: "application/json" };
      if (csrfToken) result["X-CSRF-Token"] = csrfToken;
      if (stored?.token) result["X-Chat-Token"] = stored.token;
      return result;
    },
    [csrfToken],
  );

  const load = useCallback(
    async (stored: Stored | null = session) => {
      if (!stored) return;
      const last = messages.at(-1);
    const after = last ? `?after=${last.sequence}` : "";
      const response = await fetch(`/bff/api/v1/chat/sessions/${stored.sessionId}${after}`, { headers: headers(stored), cache: "no-store" });
      if (response.status === 404) {
        writeStored(widget.id, null);
        setSession(null);
        setStage(firstStage(widget));
        return;
      }
      if (!response.ok) return;
      const loaded = (await response.json()) as VisitorChat;
      setChat(loaded);
      setMessages((current) => mergeMessages(current, loaded.messages));
    },
    [session, messages, headers, widget],
  );

  // A chat of this visit carries on after a page reload.
  useEffect(() => {
    const stored = readStored(widget.id);
    if (!stored) return;
    let cancelled = false;
    fetch(`/bff/api/v1/chat/sessions/${stored.sessionId}`, { headers: headers(stored), cache: "no-store" })
      .then((response) => (response.ok ? (response.json() as Promise<VisitorChat>) : null))
      .then((loaded) => {
        if (cancelled) return;
        if (!loaded) {
          writeStored(widget.id, null);
          return;
        }
        setSession(stored);
        setStage("chat");
        setChat(loaded);
        setMessages(loaded.messages);
      })
      .catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [widget.id, headers]);

  useEffect(() => {
    const last = list.current?.lastElementChild as HTMLElement | null | undefined;
    if (typeof last?.scrollIntoView === "function") last.scrollIntoView({ block: "nearest" });
  }, [messages.length]);

  // Visitors have no live connection: the chat reloads every few seconds while it is open.
  usePolling(() => void load(), 3000, stage === "chat" && chat?.state !== "Ended");

  async function start(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const response = await fetch(`/bff/api/v1/chat/widgets/${widget.id}/sessions`, {
        method: "POST",
        headers: headers(null),
        body: JSON.stringify({ name: signedIn ? null : name.trim(), email: signedIn ? null : email.trim(), language: locale, message: text.trim() || null, origin, ...noticeField }),
      });
      const body = (await response.json().catch(() => ({}))) as { sessionId?: string; token?: string | null; code?: string };
      if (!response.ok || !body.sessionId) {
        if (body.code === "chat-offline") {
          setStage("offline");
          return;
        }
        setError(body.code === "rate-limited" ? t("rateLimited") : response.status === 400 ? t("invalid") : t("failed"));
        return;
      }
      const stored = { sessionId: body.sessionId, token: body.token ?? null };
      writeStored(widget.id, stored);
      setSession(stored);
      setText("");
      setStage("chat");
      await load(stored);
    } catch {
      setError(t("failed"));
    } finally {
      setBusy(false);
    }
  }

  async function leave(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const response = await fetch(`/bff/api/v1/chat/widgets/${widget.id}/offline-messages`, {
        method: "POST",
        headers: headers(null),
        body: JSON.stringify({ name: signedIn ? null : name.trim(), email: signedIn ? null : email.trim(), language: locale, message: text.trim(), origin, ...noticeField }),
      });
      const body = (await response.json().catch(() => ({}))) as { number?: string; code?: string };
      if (!response.ok || !body.number) {
        setError(body.code === "rate-limited" ? t("rateLimited") : response.status === 400 ? t("invalid") : t("failed"));
        return;
      }
      setTicketNumber(body.number);
      setStage("left");
    } catch {
      setError(t("failed"));
    } finally {
      setBusy(false);
    }
  }

  async function write(event: FormEvent) {
    event.preventDefault();
    if (!session || !text.trim()) return;
    setBusy(true);
    setError(null);
    try {
      const response = await fetch(`/bff/api/v1/chat/sessions/${session.sessionId}/messages`, {
        method: "POST",
        headers: headers(session),
        body: JSON.stringify({ body: text.trim() }),
      });
      if (!response.ok) {
        setError(response.status === 429 ? t("rateLimited") : t("failed"));
        return;
      }
      setText("");
      await load();
    } finally {
      setBusy(false);
    }
  }

  // Task E5: ask the virtual agent for a person; with nobody online, offer to leave the conversation.
  async function handover(leaveMessage: boolean) {
    if (!session) return;
    setBusy(true);
    setError(null);
    try {
      const response = await fetch(`/bff/api/v1/chat/sessions/${session.sessionId}/handover`, {
        method: "POST",
        headers: headers(session),
        body: JSON.stringify({ leaveMessage }),
      });
      const body = (await response.json().catch(() => ({}))) as Partial<VisitorChat> & { code?: string };
      if (!response.ok) {
        if (body.code === "chat-offline") setOfflineHandover(true);
        else setError(response.status === 429 ? t("rateLimited") : t("failed"));
        return;
      }
      setOfflineHandover(false);
      const number = body.messages?.findLast((m) => m.event === "ticket")?.body;
      if (leaveMessage && number) {
        writeStored(widget.id, null);
        setTicketNumber(number);
        setStage("left");
        return;
      }
      await load();
    } catch {
      setError(t("failed"));
    } finally {
      setBusy(false);
    }
  }

  // Task V1: a file or a photo from the camera, through the API's checks and malware scan.
  async function send(file: File, recordingSeconds?: number): Promise<boolean> {
    if (!session) return false;
    setBusy(true);
    setError(null);
    try {
      const form = new FormData();
      form.append("file", file);
      const { "Content-Type": _json, ...rest } = headers(session);
      void _json;
      const response = await fetch(`/bff/api/v1/chat/sessions/${session.sessionId}/files${recordingSeconds ? `?recordingSeconds=${recordingSeconds}` : ""}`, { method: "POST", headers: rest, body: form });
      if (!response.ok) {
        const body = (await response.json().catch(() => ({}))) as { code?: string };
        setError(
          body.code?.startsWith("recording-") ? t("recordingRefused")
            : body.code === "attachment-type-not-allowed" ? t("fileType") : body.code === "attachment-too-large" ? t("fileTooLarge")
            : body.code === "attachment-content-mismatch" ? t("fileMismatch") : response.status === 429 ? t("rateLimited") : t("failed"),
        );
        return false;
      }
      await load();
      return true;
    } catch {
      setError(t("failed"));
      return false;
    } finally {
      setBusy(false);
    }
  }

  // Files of token visitors need the chat's token, so they are fetched and saved here.
  async function download(file: ChatFile) {
    if (!session) return;
    const response = await fetch(`/bff/api/v1/chat/sessions/${session.sessionId}/files/${file.id}`, { headers: headers(session), cache: "no-store" });
    if (!response.ok) {
      setError(t("fileNotReady"));
      return;
    }
    const url = URL.createObjectURL(await response.blob());
    const link = document.createElement("a");
    link.href = url;
    link.download = file.fileName;
    link.click();
    URL.revokeObjectURL(url);
  }

  async function end() {
    if (!session) return;
    await fetch(`/bff/api/v1/chat/sessions/${session.sessionId}/end`, { method: "POST", headers: headers(session) });
    writeStored(widget.id, null);
    await load();
  }

  function restart() {
    writeStored(widget.id, null);
    setSession(null);
    setChat(null);
    setMessages([]);
    setOfflineHandover(false);
    setStage(firstStage(widget));
  }

  const greeting = textIn(widget.greeting, locale);
  const detailsNeeded = !signedIn;

  return (
    <section aria-labelledby={`${id}-title`} className="flex h-full flex-col gap-3 bg-surface p-4 text-ink" data-testid="chat-window">
      <header className="-mx-4 -mt-4 flex items-center justify-between gap-2 bg-brand px-4 py-3 text-on-brand">
        <h2 id={`${id}-title`} className="flex items-center gap-2 text-lg font-semibold">
          <MessagesSquare aria-hidden="true" className="size-5 shrink-0" />{textIn(widget.name, locale)}
        </h2>
        {onClose && (
          <button type="button" onClick={onClose} className="rounded-control border border-current px-2 py-1 font-semibold text-on-brand focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-on-brand">
            {t("close")}
          </button>
        )}
      </header>

      {(stage === "start" || stage === "offline") && (
        <form onSubmit={stage === "start" ? start : leave} className="space-y-3" noValidate>
          <p>{stage === "start" ? greeting || t("startIntro") : t("offlineIntro")}</p>
          {detailsNeeded && (
            <>
              <div>
                <label htmlFor={`${id}-name`} className="font-semibold">{t("name")}</label>
                <input id={`${id}-name`} autoComplete="name" required maxLength={200} value={name} onChange={(e) => setName(e.target.value)} className="block w-full rounded-control border border-line bg-surface px-3 py-2" />
              </div>
              <div>
                <label htmlFor={`${id}-email`} className="font-semibold">{t("email")}</label>
                <input id={`${id}-email`} type="email" dir="ltr" autoComplete="email" required maxLength={254} value={email} onChange={(e) => setEmail(e.target.value)} className="block w-full rounded-control border border-line bg-surface px-3 py-2" aria-describedby={`${id}-email-help`} />
                <p id={`${id}-email-help`} className="text-sm text-ink-muted">{t("emailHelp")}</p>
              </div>
            </>
          )}
          <div>
            <label htmlFor={`${id}-first`} className="font-semibold">{stage === "start" ? t("firstMessage") : t("offlineMessage")}</label>
            <textarea id={`${id}-first`} dir="auto" rows={3} maxLength={4000} required={stage === "offline"} value={text} onChange={(e) => setText(e.target.value)} className="block w-full rounded-control border border-line bg-surface px-3 py-2" />
          </div>
          {!signedIn && noticePublished && <PrivacyNoticeCheckbox locale={locale} checked={noticeAccepted} onChange={setNoticeAccepted} />}
          {error && <p role="alert" className="text-bad">{error}</p>}
          <button
            type="submit"
            disabled={busy || (detailsNeeded && (!name.trim() || !email.trim())) || (stage === "offline" && text.trim().length < 3) || (!signedIn && noticePublished === true && !noticeAccepted)}
            className="rounded-control bg-brand px-4 py-2 font-semibold text-on-brand disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand"
          >
            {stage === "start" ? t("start") : t("send")}
          </button>
        </form>
      )}

      {stage === "left" && (
        <div role="status" className="space-y-2">
          <p>{t("left", { number: ticketNumber ?? "" })}</p>
          <button type="button" onClick={restart} className="font-semibold text-brand underline">{t("again")}</button>
        </div>
      )}

      {stage === "chat" && (
        <>
          <p role="status" className="text-sm text-ink-muted">
            {chat?.state === "Active" ? t("with", { agent: chat.agentName ?? "" }) : chat?.state === "Ended" ? t("ended") : chat?.state === "Assistant" ? t("withAssistant") : t("waiting")}
          </p>
          <ol ref={list} tabIndex={0} className="flex-1 space-y-2 overflow-y-auto rounded-control focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand" aria-live="polite" aria-label={t("messages")}>
            {messages.map((message) => (
              <li key={message.id} className={message.sender === "System" ? "text-center text-sm text-ink-muted" : message.sender === "Visitor" ? "ms-8 rounded-card rounded-ee-none bg-brand-soft p-3 text-ink" : "me-8 rounded-card rounded-es-none border border-line bg-surface-muted p-3 text-ink"}>
                {message.sender === "System" ? (
                  t(`events.${message.event === "accepted" || message.event === "transferred" || message.event === "ended" || message.event === "ticket" || message.event === "handover" ? message.event : "other"}`, {
                    agent: message.authorName ?? "",
                    number: message.body,
                  })
                ) : (
                  <>
                    <span className="block text-xs font-semibold">
                      {message.sender === "Visitor" ? t("you") : message.sender === "Assistant" ? t("assistant") : message.authorName ?? t("agent")}
                    </span>
                    {message.file ? (
                      <span className="block">
                        {message.file.downloadable ? (
                          <button type="button" onClick={() => void download(message.file!)} className="font-semibold text-brand underline" dir="auto">
                            {t("fileDownload", { name: message.file.fileName })}
                          </button>
                        ) : (
                          <span dir="auto">{t(message.file.scanStatus === "Infected" ? "fileRejected" : "fileChecking", { name: message.file.fileName })}</span>
                        )}
                      </span>
                    ) : (
                      <span dir="auto" className="whitespace-pre-wrap break-words">{message.body}</span>
                    )}
                    {message.sender === "Assistant" && message.services && message.services.length > 0 && (
                      <span className="mt-1 block text-xs text-ink-muted">
                        {t("services")}{" "}
                        {message.services.map((service, index) => (
                          <span key={service.id}>
                            {index > 0 && (locale === "ar" ? "، " : ", ")}
                            <a href={`/${locale}/catalog/${service.id}`} target="_blank" rel="noopener noreferrer" className="font-semibold text-brand underline" dir="auto">
                              {textIn(service.name, locale) || service.code}
                            </a>
                          </span>
                        ))}
                      </span>
                    )}
                    {message.sender === "Assistant" && message.citations && message.citations.length > 0 && (
                      <span className="mt-1 block text-xs text-ink-muted">
                        {t("sources")}{" "}
                        {message.citations.map((article, index) => (
                          <span key={article.id}>
                            {index > 0 && (locale === "ar" ? "، " : ", ")}
                            <a href={`/${locale}/help/articles/${article.id}`} target="_blank" rel="noopener noreferrer" className="font-semibold text-brand underline" dir="ltr">
                              {article.number}
                            </a>
                          </span>
                        ))}
                      </span>
                    )}
                  </>
                )}
              </li>
            ))}
          </ol>
          {chat?.state === "Ended" ? (
            <button type="button" onClick={restart} className="font-semibold text-brand underline">{t("again")}</button>
          ) : (
            <form onSubmit={write} className="space-y-2" noValidate>
              <label htmlFor={`${id}-text`} className="sr-only">{t("yourMessage")}</label>
              <textarea id={`${id}-text`} dir="auto" rows={2} maxLength={4000} value={text} onChange={(e) => setText(e.target.value)} placeholder={t("yourMessage")} className="block w-full rounded-control border border-line bg-surface px-3 py-2" />
              {error && <p role="alert" className="text-bad">{error}</p>}
              {offlineHandover && (
                <div role="alert" className="space-y-2 rounded-control border border-warn p-2 text-sm">
                  <p>{t("handoverOffline")}</p>
                  <button type="button" disabled={busy} onClick={() => void handover(true)} className="rounded-control bg-brand px-3 py-1 font-semibold text-on-brand disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand">
                    {t("leaveConversation")}
                  </button>
                </div>
              )}
              <div className="flex flex-wrap gap-2">
                <button type="button" disabled={busy} onClick={() => filePicker.current?.click()} className="rounded-control border border-line px-3 py-2 text-sm font-semibold disabled:opacity-60">
                  {t("attach")}
                </button>
                <input
                  ref={filePicker}
                  type="file"
                  hidden
                  tabIndex={-1}
                  aria-hidden="true"
                  onChange={(e) => {
                    const file = e.target.files?.[0];
                    e.target.value = "";
                    if (file) void send(file);
                  }}
                />
                <CameraButtons onFile={(file) => void send(file)} disabled={busy} />
                <ScreenRecorder options={recording} disabled={busy} onKeep={async (file, seconds) => {
                  if (!(await send(file, seconds))) throw new Error("");
                }} />
              </div>
              <div className="flex flex-wrap gap-2">
                <button type="submit" disabled={busy || !text.trim()} className="rounded-control bg-brand px-4 py-2 font-semibold text-on-brand disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand">{t("send")}</button>
                {chat?.state === "Assistant" && (
                  <button type="button" disabled={busy} onClick={() => void handover(false)} className="rounded-control border border-brand px-4 py-2 font-semibold text-brand disabled:opacity-60">
                    {t("talkToPerson")}
                  </button>
                )}
                <button type="button" onClick={end} className="rounded-control border border-line px-4 py-2 font-semibold">{t("end")}</button>
              </div>
            </form>
          )}
        </>
      )}
    </section>
  );
}
