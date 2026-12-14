/**
 * Screen and voice recording (module 31, task S1; decisions 14 and 15 of the Phase 4 plan): what
 * the recorder may do here (`GET /api/v1/recording`), and the browser's support for it. The
 * recording is made in the browser with `getDisplayMedia` and `MediaRecorder`, kept only after the
 * person watched it, and attached through the existing checked and scanned uploads with
 * `recordingSeconds`.
 */

export interface RecordingOptions {
  /** Recording is on and the tenant accepts WebM or MP4 files. */
  enabled: boolean;
  /** Longest recording in seconds. */
  maxSeconds: number;
  /** The microphone may be used. */
  microphone: boolean;
  /** Largest file: the tenant's attachment limit. */
  maxBytes: number;
  maxSizeMb: number;
  /** Which of webm and mp4 the tenant accepts. */
  fileTypes: string[];
  /** Task S2: co-browse is on. */
  cobrowse: boolean;
}

/** Settings → Recording and co-browse (settings.manage). */
export interface RecordingSettings {
  recordingEnabled: boolean;
  maxSeconds: number;
  microphone: boolean;
  /** Task S2: co-browse of the portal. */
  cobrowseEnabled: boolean;
}

/** Choices of the longest recording, in seconds (30 seconds to 30 minutes). */
export const recordingLengths = [30, 60, 120, 180, 300, 600, 900, 1200, 1800] as const;

/** The recorder's longest bit rate: enough for a readable screen. */
const maxBitsPerSecond = 2_500_000;

/**
 * Whether this browser can record the screen: `getDisplayMedia` and `MediaRecorder` (desktop
 * browsers; phones have neither and get the camera and a voice note). In a frame the embedding page
 * must allow `display-capture`, which the chat widget's websites usually do not.
 */
export function canRecordScreen(): boolean {
  if (typeof window === "undefined" || typeof navigator === "undefined") return false;
  const devices = navigator.mediaDevices as (MediaDevices & { getDisplayMedia?: unknown }) | undefined;
  if (typeof devices?.getDisplayMedia !== "function" || typeof window.MediaRecorder !== "function") return false;
  const policy = (document as Document & { featurePolicy?: { allowsFeature(feature: string): boolean } }).featurePolicy;
  return policy ? policy.allowsFeature("display-capture") : true;
}

/** The recorder's format: WebM where the tenant takes it and the browser records it, else MP4; null when neither. */
export function pickFormat(fileTypes: readonly string[], isTypeSupported: (type: string) => boolean): { mimeType: string; extension: "webm" | "mp4" } | null {
  const candidates: { mimeType: string; extension: "webm" | "mp4" }[] = [
    ...(fileTypes.includes("webm")
      ? (["video/webm;codecs=vp9,opus", "video/webm;codecs=vp8,opus", "video/webm"] as const).map((mimeType) => ({ mimeType, extension: "webm" as const }))
      : []),
    ...(fileTypes.includes("mp4") ? (["video/mp4;codecs=avc1,mp4a", "video/mp4"] as const).map((mimeType) => ({ mimeType, extension: "mp4" as const })) : []),
  ];
  return candidates.find((c) => isTypeSupported(c.mimeType)) ?? null;
}

/** A bit rate that keeps the longest recording under the size limit (with room for the container). */
export function bitsPerSecond(maxBytes: number, maxSeconds: number): number {
  return Math.max(250_000, Math.min(maxBitsPerSecond, Math.floor((maxBytes * 8 * 0.85) / Math.max(1, maxSeconds))));
}

/** "m:ss" in the given digits. */
export function clock(seconds: number, format: (n: number) => string = String): string {
  const whole = Math.max(0, Math.floor(seconds));
  return `${format(Math.floor(whole / 60))}:${format(whole % 60).padStart(2, format(0))}`;
}

/** The recording's file name: screen-recording-20261214-0930.webm. */
export function recordingFileName(at: Date, extension: string): string {
  const two = (n: number) => String(n).padStart(2, "0");
  return `screen-recording-${at.getFullYear()}${two(at.getMonth() + 1)}${two(at.getDate())}-${two(at.getHours())}${two(at.getMinutes())}.${extension}`;
}

/** The upload path of a recording: the place's own upload with its length. */
export function withRecordingSeconds(path: string, seconds: number): string {
  return `${path}${path.includes("?") ? "&" : "?"}recordingSeconds=${Math.max(1, Math.round(seconds))}`;
}

/** Audio file types a phone's voice recorder makes (task E3 knows them). */
export const voiceNoteTypes = ["m4a", "mp3", "ogg", "opus", "wav", "webm", "aac", "amr"] as const;
