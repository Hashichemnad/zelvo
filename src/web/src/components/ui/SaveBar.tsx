"use client";

import type { ReactNode } from "react";
import { useTranslations } from "next-intl";
import { Button } from "./Button";

export interface SaveBarProps {
  /** Whether the form has changes that are not saved yet (said in words, not only by the bar). */
  dirty?: boolean;
  busy?: boolean;
  /** The outcome of the last save, read out politely. */
  status?: ReactNode;
  statusTone?: "ok" | "bad" | "muted";
  saveLabel?: string;
  busyLabel?: string;
  /** The form the save button submits, when the bar is outside it. */
  form?: string;
  disabled?: boolean;
  /** Puts the form back as it was saved; shown while there are changes. */
  onDiscard?: () => void;
  /** Other buttons, before Save. */
  extra?: ReactNode;
  testId?: string;
  /** A form's own status line (which is its own live region), instead of `status`. */
  statusSlot?: ReactNode;
}

/**
 * The sticky save bar of a settings form (task U4, UI-2): stays at the bottom of the screen while
 * the form scrolls, says whether there are unsaved changes, and holds Save (and Discard).
 * The outcome is a polite live region; nothing is said by colour alone.
 */
export function SaveBar({ dirty, busy = false, status, statusTone = "muted", saveLabel, busyLabel, form, disabled, onDiscard, extra, testId = "save-bar", statusSlot }: SaveBarProps) {
  const t = useTranslations("ui.saveBar");
  const tone = statusTone === "ok" ? "text-ok" : statusTone === "bad" ? "text-bad" : "text-ink-muted";
  return (
    <div
      className="sticky bottom-0 z-10 -mx-1 mt-4 flex flex-wrap items-center gap-3 rounded-card border border-line bg-surface px-(--space-card) py-3 shadow-raised"
      data-testid={testId}
    >
      {statusSlot !== undefined ? <div className="min-w-0 flex-1 text-sm">{statusSlot}</div> : (
      <p role="status" aria-live="polite" className={`min-w-0 flex-1 text-sm ${tone}`}>
        {/* New changes after a save say so instead of "Saved"; a failure stays until the next save. */}
        {dirty && statusTone !== "bad" ? <span className="font-semibold text-ink" data-testid="save-bar-dirty">{t("unsaved")}</span> : (status ?? "")}
      </p>
      )}
      {extra}
      {onDiscard && dirty && (
        <Button variant="secondary" onClick={onDiscard} disabled={busy}>{t("discard")}</Button>
      )}
      <Button type="submit" form={form} disabled={busy || disabled}>{busy ? (busyLabel ?? t("saving")) : (saveLabel ?? t("save"))}</Button>
    </div>
  );
}
