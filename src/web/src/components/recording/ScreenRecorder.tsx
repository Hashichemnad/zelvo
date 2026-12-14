"use client";

import { useCallback, useEffect, useId, useRef, useState, useSyncExternalStore } from "react";
import { useLocale, useTranslations } from "next-intl";
import { Circle, Mic, MonitorUp, Square } from "lucide-react";
import { Button } from "@/components/ui/Button";
import { Dialog } from "@/components/ui/Dialog";
import { formatNumber, type DigitSystem } from "@/lib/format";
import {
  bitsPerSecond, canRecordScreen, clock, pickFormat, recordingFileName, voiceNoteTypes, type RecordingOptions,
} from "@/lib/recording";

type Stage = "idle" | "intro" | "starting" | "recording" | "preview" | "uploading";

interface Recorded {
  file: File;
  url: string;
  seconds: number;
  /** Why it stopped: the person, the longest length, the size limit, or the browser's own "Stop sharing". */
  stoppedBy: "person" | "time" | "size" | "ended";
}

export interface ScreenRecorderProps {
  /** What the recorder may do here (`GET /api/v1/recording`); nothing is shown while it is off. */
  options: RecordingOptions | null;
  /** Attach the kept recording through the place's own checked and scanned upload. Throws a message to show when refused. */
  onKeep: (file: File, seconds: number) => Promise<void>;
  /** Any file chosen instead on phones (a voice note), through the place's ordinary upload. */
  onFile?: (file: File) => void;
  /** File types the place accepts, for the voice note on phones. */
  allowed?: readonly string[] | null;
  /** Open the recorder's notice at once (the agent's link, `?record=1`). */
  autoOpen?: boolean;
  disabled?: boolean;
  digits?: DigitSystem;
  className?: string;
}

/**
 * "Record my screen" (module 31, task S1; decisions 14 and 15): one click opens a notice (the screen
 * may show personal data; close what should not be seen) and the choice of the microphone; the
 * browser then asks which tab, window or screen to share. A bar with the time and Stop stays visible
 * while recording, which ends at the tenant's longest length or size. The person watches the
 * recording and keeps or discards it; only a kept recording is uploaded. Browsers that cannot record
 * the screen (phones) get a voice note instead, beside J1's camera buttons.
 */
const subscribeNothing = () => () => undefined;

export function ScreenRecorder({ options, onKeep, onFile, allowed, autoOpen = false, disabled = false, digits = "latn", className = "" }: ScreenRecorderProps) {
  const t = useTranslations("recording");
  const locale = useLocale();
  const id = useId();
  // Whether the browser can record its screen: unknown (null) while rendered on the server.
  const supported = useSyncExternalStore(subscribeNothing, canRecordScreen, () => null);
  const [stage, setStage] = useState<Stage>("idle");
  // The agent's link (`?record=1`) opens the notice once, as soon as the browser is known to record.
  const [autoOpened, setAutoOpened] = useState(false);
  if (autoOpen && !autoOpened && supported && options?.enabled) {
    setAutoOpened(true);
    if (stage === "idle") setStage("intro");
  }
  const [useMicrophone, setUseMicrophone] = useState(false);
  const [elapsed, setElapsed] = useState(0);
  const [recorded, setRecorded] = useState<Recorded | null>(null);
  const [message, setMessage] = useState<{ text: string; bad: boolean } | null>(null);
  const [announcement, setAnnouncement] = useState("");
  const [confirmDiscard, setConfirmDiscard] = useState(false);
  const voice = useRef<HTMLInputElement>(null);
  const recorder = useRef<MediaRecorder | null>(null);
  const streams = useRef<MediaStream[]>([]);
  const timer = useRef<ReturnType<typeof setInterval> | null>(null);
  const stopReason = useRef<Recorded["stoppedBy"]>("person");
  const startedAt = useRef(0);

  const number = useCallback((n: number) => formatNumber(n, locale, digits), [locale, digits]);

  const release = useCallback(() => {
    if (timer.current) clearInterval(timer.current);
    timer.current = null;
    for (const stream of streams.current) for (const track of stream.getTracks()) track.stop();
    streams.current = [];
  }, []);

  // Nothing keeps recording or holds the screen once the page goes.
  useEffect(() => () => {
    if (recorder.current?.state === "recording") recorder.current.stop();
    release();
  }, [release]);

  useEffect(() => () => {
    if (recorded) URL.revokeObjectURL(recorded.url);
  }, [recorded]);

  if (!options?.enabled) return null;

  const voiceAllowed = (allowed ?? []).some((e) => (voiceNoteTypes as readonly string[]).includes(e.toLowerCase()));
  if (supported === false) {
    return (
      <div className={`space-y-2 text-sm ${className}`} data-testid="screen-recorder-unsupported">
        <p className="text-ink-muted">{t("unsupported")}</p>
        {onFile && voiceAllowed && (
          <>
            <Button variant="secondary" size="sm" icon={<Mic aria-hidden="true" className="size-4" />} disabled={disabled} onClick={() => voice.current?.click()}>
              {t("voiceNote")}
            </Button>
            <input ref={voice} type="file" accept="audio/*" capture="user" hidden tabIndex={-1} aria-hidden="true"
              onChange={(e) => {
                const file = e.target.files?.[0];
                e.target.value = "";
                if (file) onFile(file);
              }} />
          </>
        )}
      </div>
    );
  }
  if (supported === null) return null;

  function stop(reason: Recorded["stoppedBy"]) {
    stopReason.current = reason;
    if (recorder.current?.state === "recording") recorder.current.stop();
  }

  async function start() {
    if (!options) return;
    setMessage(null);
    setStage("starting");
    const format = pickFormat(options.fileTypes, (type) => MediaRecorder.isTypeSupported(type));
    if (!format) {
      setStage("idle");
      setMessage({ text: t("noFormat"), bad: true });
      return;
    }
    let screen: MediaStream;
    try {
      screen = await navigator.mediaDevices.getDisplayMedia({ video: { frameRate: { ideal: 15, max: 30 } }, audio: false });
    } catch (error) {
      setStage("idle");
      setMessage({ text: error instanceof DOMException && error.name === "NotAllowedError" ? t("cancelled") : t("failed"), bad: error instanceof DOMException && error.name !== "NotAllowedError" });
      return;
    }
    streams.current = [screen];
    let microphoneNote = false;
    let tracks: MediaStreamTrack[] = [...screen.getVideoTracks()];
    if (options.microphone && useMicrophone) {
      try {
        const mic = await navigator.mediaDevices.getUserMedia({ audio: true });
        streams.current.push(mic);
        tracks = [...tracks, ...mic.getAudioTracks()];
      } catch {
        microphoneNote = true;
      }
    }
    const chunks: Blob[] = [];
    let size = 0;
    let media: MediaRecorder;
    try {
      media = new MediaRecorder(new MediaStream(tracks), { mimeType: format.mimeType, videoBitsPerSecond: bitsPerSecond(options.maxBytes, options.maxSeconds) });
    } catch {
      release();
      setStage("idle");
      setMessage({ text: t("failed"), bad: true });
      return;
    }
    media.ondataavailable = (event) => {
      if (event.data.size === 0) return;
      chunks.push(event.data);
      size += event.data.size;
      if (size >= options.maxBytes * 0.95) stop("size");
    };
    media.onstop = () => {
      const seconds = Math.max(1, Math.round((Date.now() - startedAt.current) / 1000));
      release();
      const type = format.mimeType.split(";")[0];
      const file = new File(chunks, recordingFileName(new Date(), format.extension), { type });
      if (file.size === 0 || file.size > options.maxBytes) {
        setStage("idle");
        setMessage({ text: file.size === 0 ? t("failed") : t("tooLarge", { size: options.maxSizeMb }), bad: true });
        return;
      }
      setRecorded({ file, url: URL.createObjectURL(file), seconds: Math.min(seconds, options.maxSeconds), stoppedBy: stopReason.current });
      setConfirmDiscard(false);
      setStage("preview");
      setAnnouncement(t("stopped"));
    };
    for (const track of screen.getVideoTracks()) track.addEventListener("ended", () => stop("ended"));
    recorder.current = media;
    stopReason.current = "person";
    startedAt.current = Date.now();
    setElapsed(0);
    media.start(1000);
    timer.current = setInterval(() => {
      const seconds = (Date.now() - startedAt.current) / 1000;
      setElapsed(seconds);
      if (seconds >= options.maxSeconds) stop("time");
    }, 250);
    setStage("recording");
    setAnnouncement(microphoneNote ? `${t("started")} ${t("microphoneRefused")}` : t("started"));
  }

  async function keep() {
    if (!recorded) return;
    setStage("uploading");
    setMessage(null);
    try {
      await onKeep(recorded.file, recorded.seconds);
      setRecorded(null);
      setStage("idle");
      setMessage({ text: t("attached"), bad: false });
    } catch (error) {
      setStage("preview");
      setMessage({ text: error instanceof Error && error.message ? error.message : t("uploadFailed"), bad: true });
    }
  }

  function discard() {
    setRecorded(null);
    setConfirmDiscard(false);
    setStage("idle");
    setMessage({ text: t("discarded"), bad: false });
  }

  const max = clock(options.maxSeconds, number);
  const previewOpen = stage === "preview" || stage === "uploading";
  return (
    <div id="record" className={`space-y-2 ${className}`} data-testid="screen-recorder">
      <div className="flex flex-wrap items-center gap-2">
        {recorded && !previewOpen ? (
          <Button variant="secondary" size="sm" icon={<MonitorUp aria-hidden="true" className="size-4" />} onClick={() => setStage("preview")} data-testid="screen-recorder-pending">
            {t("pending", { length: clock(recorded.seconds, number) })}
          </Button>
        ) : (
          <Button variant="secondary" size="sm" icon={<MonitorUp aria-hidden="true" className="size-4" />} disabled={disabled || stage !== "idle"}
            onClick={() => setStage("intro")} data-testid="screen-recorder-open">
            {t("open")}
          </Button>
        )}
      </div>

      <Dialog
        open={stage === "intro" || stage === "starting"}
        onOpenChange={(open) => { if (!open && stage === "intro") setStage("idle"); }}
        title={t("introTitle")}
        description={t("introLead", { length: max })}
        footer={
          <>
            <Button variant="secondary" onClick={() => setStage("idle")} disabled={stage === "starting"}>{t("cancel")}</Button>
            <Button onClick={() => void start()} disabled={stage === "starting"} icon={<Circle aria-hidden="true" className="size-4" />} data-testid="screen-recorder-start">
              {stage === "starting" ? t("starting") : t("start")}
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          <ul className="list-disc space-y-1 ps-5 text-sm">
            <li>{t("noticePersonal")}</li>
            <li>{t("noticeChoose")}</li>
            <li>{t("noticePreview")}</li>
          </ul>
          {options.microphone && (
            <label className="flex items-start gap-2">
              <input type="checkbox" className="mt-1" checked={useMicrophone} onChange={(e) => setUseMicrophone(e.target.checked)} aria-describedby={`${id}-mic-help`} />
              <span>
                <span className="font-semibold">{t("microphone")}</span>
                <span id={`${id}-mic-help`} className="block text-sm text-ink-muted">{t("microphoneHelp")}</span>
              </span>
            </label>
          )}
        </div>
      </Dialog>

      {stage === "recording" && (
        <div role="region" aria-label={t("barLabel")} data-testid="screen-recorder-bar"
          className="fixed inset-x-4 bottom-4 z-50 mx-auto flex max-w-md flex-wrap items-center gap-3 rounded-card border border-line bg-surface p-3 text-ink shadow-raised">
          <span className="flex items-center gap-2 font-semibold">
            <Circle aria-hidden="true" className="size-3 fill-bad text-bad" />
            {t("recording")}
          </span>
          <span role="timer" className="tabular-nums" aria-label={t("timerLabel")}>
            {t("elapsed", { elapsed: clock(elapsed, number), max })}
          </span>
          <Button size="sm" variant="danger" className="ms-auto" icon={<Square aria-hidden="true" className="size-4" />} onClick={() => stop("person")} data-testid="screen-recorder-stop">
            {t("stop")}
          </Button>
        </div>
      )}

      <Dialog
        open={previewOpen}
        onOpenChange={(open) => { if (!open && stage === "preview") setStage("idle"); }}
        title={t("previewTitle")}
        description={recorded ? t("previewLead", { length: clock(recorded.seconds, number) }) : undefined}
        footer={recorded && (confirmDiscard ? (
          <>
            <Button variant="secondary" onClick={() => setConfirmDiscard(false)} autoFocus>{t("keepIt")}</Button>
            <Button variant="danger" onClick={discard} data-testid="screen-recorder-discard-confirm">{t("discardConfirm")}</Button>
          </>
        ) : (
          <>
            <Button variant="secondary" onClick={() => setConfirmDiscard(true)} disabled={stage === "uploading"} data-testid="screen-recorder-discard">{t("discard")}</Button>
            <Button onClick={() => void keep()} disabled={stage === "uploading"} data-testid="screen-recorder-keep">
              {stage === "uploading" ? t("attaching") : t("keep")}
            </Button>
          </>
        ))}
      >
        {recorded && (
          <div className="space-y-2">
            {recorded.stoppedBy !== "person" && <p className="text-sm text-ink-muted">{t(`stoppedBy.${recorded.stoppedBy}`)}</p>}
            {/* The person's own recording, shown before anything leaves the device. Captions do not apply: it is a recording they just made. */}
            <video src={recorded.url} controls className="w-full rounded-control border border-line bg-black" data-testid="screen-recorder-preview" />
            {confirmDiscard && <p role="alert" className="font-semibold">{t("discardQuestion")}</p>}
            {message?.bad && <p role="alert" className="text-bad">{message.text}</p>}
          </div>
        )}
      </Dialog>

      <p className="sr-only" aria-live="polite">{announcement}</p>
      {message && !previewOpen && (
        <p role="status" className={message.bad ? "text-sm text-bad" : "text-sm text-ok"}>{message.text}</p>
      )}
    </div>
  );
}
