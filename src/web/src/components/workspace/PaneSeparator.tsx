"use client";

import { useCallback, useEffect, useRef, useState, type KeyboardEvent, type PointerEvent } from "react";

const step = 16;

function readWidth(key: string, fallback: number, min: number, max: number): number {
  try {
    const value = Number(window.localStorage.getItem(key));
    return Number.isFinite(value) && value >= min && value <= max ? value : fallback;
  } catch {
    return fallback;
  }
}

/**
 * A pane's width the person sets by dragging or with the keyboard (task U2), kept on the device.
 * Starts at `fallback` on the server and before the browser has read the stored width.
 */
export function usePaneWidth(key: string, fallback: number, min: number, max: number) {
  const [width, setWidth] = useState(fallback);
  useEffect(() => {
    const load = () => setWidth(readWidth(key, fallback, min, max));
    load();
    // Another tab changed it.
    window.addEventListener("storage", load);
    return () => window.removeEventListener("storage", load);
  }, [key, fallback, min, max]);
  const set = useCallback((next: number) => {
    const clamped = Math.round(Math.min(max, Math.max(min, next)));
    setWidth(clamped);
    try {
      window.localStorage.setItem(key, String(clamped));
    } catch {
      // Storage refused: the width lasts for this visit only.
    }
  }, [key, min, max]);
  return [width, set] as const;
}

/**
 * The handle between two workspace panes (WAI-ARIA window splitter): a focusable vertical
 * separator with its value; arrow keys widen or narrow the pane by 16 px (following the reading
 * direction, so they are mirrored in Arabic), Home and End go to the narrowest and widest, and a
 * pointer drag works too (WCAG 2.5.7: the keys are the single-pointer alternative to dragging).
 * Only shown where the panes stand side by side.
 */
export function PaneSeparator({ label, width, min, max, onChange, side, className = "" }: {
  label: string;
  width: number;
  min: number;
  max: number;
  onChange: (width: number) => void;
  /** Which pane it sizes: the one at the inline start (the list) or at the inline end (the context). */
  side: "start" | "end";
  className?: string;
}) {
  const drag = useRef<{ x: number; width: number; rtl: boolean } | null>(null);

  // Growing the start pane means moving toward the inline end, and the other way round.
  const growKey = (rtl: boolean) => (side === "start") !== rtl ? "ArrowRight" : "ArrowLeft";

  function keyDown(event: KeyboardEvent<HTMLDivElement>) {
    const rtl = getComputedStyle(event.currentTarget).direction === "rtl";
    const grow = growKey(rtl);
    const shrink = grow === "ArrowRight" ? "ArrowLeft" : "ArrowRight";
    let next: number | null = null;
    if (event.key === grow) next = width + step;
    else if (event.key === shrink) next = width - step;
    else if (event.key === "Home") next = min;
    else if (event.key === "End") next = max;
    if (next !== null) {
      event.preventDefault();
      onChange(next);
    }
  }

  function pointerDown(event: PointerEvent<HTMLDivElement>) {
    drag.current = { x: event.clientX, width, rtl: getComputedStyle(event.currentTarget).direction === "rtl" };
    event.currentTarget.setPointerCapture(event.pointerId);
  }

  function pointerMove(event: PointerEvent<HTMLDivElement>) {
    const start = drag.current;
    if (!start) return;
    const dx = event.clientX - start.x;
    const towardEnd = start.rtl ? -dx : dx;
    onChange(start.width + (side === "start" ? towardEnd : -towardEnd));
  }

  return (
    <div
      role="separator"
      aria-orientation="vertical"
      aria-label={label}
      aria-valuenow={width}
      aria-valuemin={min}
      aria-valuemax={max}
      tabIndex={0}
      onKeyDown={keyDown}
      onPointerDown={pointerDown}
      onPointerMove={pointerMove}
      onPointerUp={() => { drag.current = null; }}
      onPointerCancel={() => { drag.current = null; }}
      className={`group relative w-3 cursor-col-resize touch-none select-none self-stretch rounded focus-visible:outline-2 focus-visible:outline-brand ${className}`}
      data-testid={`pane-separator-${side}`}
    >
      <span aria-hidden="true" className="absolute inset-y-0 start-1/2 w-px bg-line group-hover:w-0.5 group-hover:bg-brand group-focus-visible:bg-brand" />
    </div>
  );
}
