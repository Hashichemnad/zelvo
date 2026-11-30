"use client";

import { useId, useRef, type KeyboardEvent, type ReactNode } from "react";

export interface TabItem {
  key: string;
  label: ReactNode;
  content: ReactNode;
}

/**
 * Tabs (UI-2, the ARIA tabs pattern): arrow keys move between tabs (mirrored in Arabic by the
 * document's direction), Home and End go to the first and last, only the selected tab is in the
 * tab order.
 */
export function Tabs({ label, items, value, onChange }: { label: string; items: TabItem[]; value: string; onChange: (key: string) => void }) {
  const id = useId();
  const refs = useRef<(HTMLButtonElement | null)[]>([]);
  const index = Math.max(0, items.findIndex((i) => i.key === value));

  function keyDown(event: KeyboardEvent<HTMLButtonElement>) {
    const rtl = getComputedStyle(event.currentTarget).direction === "rtl";
    const forward = rtl ? "ArrowLeft" : "ArrowRight";
    const back = rtl ? "ArrowRight" : "ArrowLeft";
    let next = -1;
    if (event.key === forward) next = (index + 1) % items.length;
    else if (event.key === back) next = (index - 1 + items.length) % items.length;
    else if (event.key === "Home") next = 0;
    else if (event.key === "End") next = items.length - 1;
    if (next >= 0) {
      event.preventDefault();
      onChange(items[next]!.key);
      refs.current[next]?.focus();
    }
  }

  return (
    <div>
      <div role="tablist" aria-label={label} className="flex gap-1 overflow-x-auto border-b border-line">
        {items.map((item, i) => (
          <button
            key={item.key}
            ref={(el) => { refs.current[i] = el; }}
            type="button"
            role="tab"
            id={`${id}-tab-${item.key}`}
            aria-selected={i === index}
            aria-controls={`${id}-panel-${item.key}`}
            tabIndex={i === index ? 0 : -1}
            onClick={() => onChange(item.key)}
            onKeyDown={keyDown}
            className={`-mb-px whitespace-nowrap border-b-2 px-3 py-2 text-sm font-semibold ${i === index ? "border-brand text-brand" : "border-transparent text-ink-muted hover:text-ink"}`}
          >
            {item.label}
          </button>
        ))}
      </div>
      {items.map((item, i) => (
        <div key={item.key} role="tabpanel" id={`${id}-panel-${item.key}`} aria-labelledby={`${id}-tab-${item.key}`} hidden={i !== index} tabIndex={0} className="pt-4">
          {item.content}
        </div>
      ))}
    </div>
  );
}
