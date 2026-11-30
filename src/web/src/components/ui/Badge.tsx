import type { ReactNode } from "react";

export type BadgeTone = "neutral" | "brand" | "ok" | "warn" | "bad";

const tones: Record<BadgeTone, string> = {
  neutral: "border-line bg-surface-muted text-ink",
  brand: "border-brand/40 bg-brand-soft text-brand",
  ok: "border-ok/40 bg-surface text-ok",
  warn: "border-warn/40 bg-surface text-warn",
  bad: "border-bad/40 bg-surface text-bad",
};

/**
 * A badge (UI-2) for states, priorities and counts. The text always says what the colour shows
 * (WCAG 1.4.1); an optional dot repeats the tone.
 */
export function Badge({ tone = "neutral", dot = false, children }: { tone?: BadgeTone; dot?: boolean; children: ReactNode }) {
  return (
    <span className={`inline-flex items-center gap-1.5 rounded-pill border px-2 py-0.5 text-xs font-semibold ${tones[tone]}`}>
      {dot && <span aria-hidden="true" className="size-1.5 rounded-full bg-current" />}
      {children}
    </span>
  );
}
