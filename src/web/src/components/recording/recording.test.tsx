import { act, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import type { ReactNode } from "react";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import { bitsPerSecond, clock, pickFormat, recordingFileName, withRecordingSeconds, type RecordingOptions } from "@/lib/recording";
import { ScreenRecorder } from "./ScreenRecorder";

const options: RecordingOptions = { enabled: true, maxSeconds: 300, microphone: true, maxBytes: 25 * 1024 * 1024, maxSizeMb: 25, fileTypes: ["webm"], cobrowse: true };

function wrap(node: ReactNode, locale: "en" | "ar" = "en") {
  return render(<NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en}>{node}</NextIntlClientProvider>);
}

/** A fake MediaRecorder that hands over one chunk when stopped. */
class FakeRecorder {
  static isTypeSupported = (type: string) => type.startsWith("video/webm");
  state = "inactive";
  ondataavailable: ((e: { data: Blob }) => void) | null = null;
  onstop: (() => void) | null = null;
  constructor(public stream: MediaStream, public init: MediaRecorderOptions) {}
  start() { this.state = "recording"; }
  stop() {
    this.state = "inactive";
    this.ondataavailable?.({ data: new Blob(["recorded"], { type: "video/webm" }) });
    this.onstop?.();
  }
}

function fakeStream(): MediaStream {
  const track = { stop: vi.fn(), addEventListener: vi.fn() };
  return { getTracks: () => [track], getVideoTracks: () => [track], getAudioTracks: () => [] } as unknown as MediaStream;
}

describe("screen recording helpers (task S1)", () => {
  it("picks WebM, then MP4, only among the tenant's types", () => {
    expect(pickFormat(["webm", "mp4"], (t) => t === "video/webm")).toEqual({ mimeType: "video/webm", extension: "webm" });
    expect(pickFormat(["mp4"], (t) => t.startsWith("video/"))).toEqual({ mimeType: "video/mp4;codecs=avc1,mp4a", extension: "mp4" });
    expect(pickFormat(["mp4"], (t) => t.startsWith("video/webm"))).toBeNull();
  });

  it("keeps the longest recording under the size limit", () => {
    expect(bitsPerSecond(25 * 1024 * 1024, 300) * 300).toBeLessThan(25 * 1024 * 1024 * 8);
    expect(bitsPerSecond(1024 * 1024 * 1024, 30)).toBe(2_500_000);
    expect(bitsPerSecond(1024, 1800)).toBe(250_000);
  });

  it("formats lengths, names files and adds the length to the upload", () => {
    expect(clock(65)).toBe("1:05");
    expect(clock(300, (n) => n.toLocaleString("ar-EG"))).toBe("٥:٠٠");
    expect(recordingFileName(new Date(2026, 11, 14, 9, 5), "webm")).toBe("screen-recording-20261214-0905.webm");
    expect(withRecordingSeconds("/v1/incidents/x/attachments", 41.6)).toBe("/v1/incidents/x/attachments?recordingSeconds=42");
    expect(withRecordingSeconds("/files?a=1", 0)).toBe("/files?a=1&recordingSeconds=1");
  });
});

describe("ScreenRecorder (task S1)", () => {
  const original = { mediaDevices: navigator.mediaDevices, MediaRecorder: window.MediaRecorder, url: URL.createObjectURL };

  afterEach(() => {
    Object.defineProperty(navigator, "mediaDevices", { value: original.mediaDevices, configurable: true });
    Object.defineProperty(window, "MediaRecorder", { value: original.MediaRecorder, configurable: true, writable: true });
    URL.createObjectURL = original.url;
    vi.unstubAllGlobals();
  });

  function supportRecording(getDisplayMedia = vi.fn(async () => fakeStream())) {
    Object.defineProperty(navigator, "mediaDevices", { value: { getDisplayMedia, getUserMedia: vi.fn(async () => fakeStream()) }, configurable: true });
    Object.defineProperty(window, "MediaRecorder", { value: FakeRecorder, configurable: true, writable: true });
    URL.createObjectURL = () => "blob:recording";
    vi.stubGlobal("MediaStream", class { constructor(public tracks: unknown[]) {} });
    return getDisplayMedia;
  }

  it("shows nothing while recording is off", () => {
    supportRecording();
    wrap(<ScreenRecorder options={{ ...options, enabled: false }} onKeep={vi.fn()} />);
    expect(screen.queryByTestId("screen-recorder")).toBeNull();
  });

  it("offers a voice note where the screen cannot be recorded", () => {
    Object.defineProperty(navigator, "mediaDevices", { value: undefined, configurable: true });
    wrap(<ScreenRecorder options={options} onKeep={vi.fn()} onFile={vi.fn()} allowed={["webm", "m4a"]} />);
    expect(screen.getByTestId("screen-recorder-unsupported")).toHaveTextContent(en.recording.unsupported);
    expect(screen.getByText(en.recording.voiceNote)).toBeInTheDocument();
  });

  it("tells about personal data, records with a visible Stop and attaches only after the preview", async () => {
    const getDisplayMedia = supportRecording();
    const onKeep = vi.fn(async () => undefined);
    wrap(<ScreenRecorder options={options} onKeep={onKeep} />);
    fireEvent.click(screen.getByTestId("screen-recorder-open"));
    expect(screen.getByRole("dialog")).toHaveTextContent(en.recording.noticePersonal);
    expect(screen.getByLabelText(new RegExp(en.recording.microphone.replace(/[()]/g, ".")))).not.toBeChecked();
    await act(async () => { fireEvent.click(screen.getByTestId("screen-recorder-start")); });
    expect(getDisplayMedia).toHaveBeenCalledWith(expect.objectContaining({ audio: false }));
    expect(screen.getByRole("region", { name: en.recording.barLabel })).toBeInTheDocument();
    expect(screen.getByRole("timer")).toHaveTextContent("0:00 of 5:00");
    expect(onKeep).not.toHaveBeenCalled();
    await act(async () => { fireEvent.click(screen.getByTestId("screen-recorder-stop")); });
    expect(screen.getByTestId("screen-recorder-preview")).toHaveAttribute("src", "blob:recording");
    await act(async () => { fireEvent.click(screen.getByTestId("screen-recorder-keep")); });
    expect(onKeep).toHaveBeenCalledWith(expect.any(File), 1);
    const file = (onKeep.mock.calls[0] as unknown as [File])[0];
    expect(file.name).toMatch(/^screen-recording-\d{8}-\d{4}\.webm$/);
    await waitFor(() => expect(screen.getByRole("status")).toHaveTextContent(en.recording.attached));
  });

  it("discards a recording after asking, without sending anything", async () => {
    supportRecording();
    const onKeep = vi.fn();
    wrap(<ScreenRecorder options={options} onKeep={onKeep} />, "ar");
    fireEvent.click(screen.getByTestId("screen-recorder-open"));
    await act(async () => { fireEvent.click(screen.getByTestId("screen-recorder-start")); });
    await act(async () => { fireEvent.click(screen.getByTestId("screen-recorder-stop")); });
    fireEvent.click(screen.getByTestId("screen-recorder-discard"));
    expect(screen.getByRole("alert")).toHaveTextContent(ar.recording.discardQuestion);
    fireEvent.click(screen.getByTestId("screen-recorder-discard-confirm"));
    expect(onKeep).not.toHaveBeenCalled();
    expect(screen.getByRole("status")).toHaveTextContent(ar.recording.discarded);
  });

  it("says so when the person cancels the browser's choice", async () => {
    supportRecording(vi.fn(async () => { throw new DOMException("no", "NotAllowedError"); }));
    wrap(<ScreenRecorder options={options} onKeep={vi.fn()} />);
    fireEvent.click(screen.getByTestId("screen-recorder-open"));
    await act(async () => { fireEvent.click(screen.getByTestId("screen-recorder-start")); });
    expect(screen.getByRole("status")).toHaveTextContent(en.recording.cancelled);
  });

  it("opens the notice at once from the agent's link", () => {
    supportRecording();
    wrap(<ScreenRecorder options={options} onKeep={vi.fn()} autoOpen />);
    expect(screen.getByRole("dialog", { name: en.recording.introTitle })).toBeInTheDocument();
  });
});
