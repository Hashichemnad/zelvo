import type { ReactNode } from "react";
import { Link } from "@/i18n/navigation";

export interface SegmentItem {
  key: string;
  href: string;
  label: ReactNode;
  current: boolean;
  testId?: string;
}

/**
 * Links that switch a page between views or filters (task U5): statuses of a register, the
 * dashboards of the reports, the parts of an area. A `<nav>` with the current link marked by
 * `aria-current="page"`, a filled pill and bold text, so the colour is never the only sign; it
 * scrolls sideways on its own on narrow screens and follows the reading direction.
 */
/** The list of a segment nav, for pages that render their own `<nav>` and items. */
export const segmentListClass = "inline-flex min-w-max flex-wrap gap-1 rounded-pill border border-line bg-surface-muted p-1 text-sm";

/** One link of a segment nav: filled and bold when it is the current one. */
export function segmentLinkClass(current: boolean): string {
  return `block rounded-pill px-3 py-1.5 transition duration-(--motion-duration) focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand ${
    current ? "bg-surface font-bold text-brand shadow-card" : "font-semibold text-ink-muted hover:bg-surface hover:text-ink"
  }`;
}

export function SegmentNav({ label, items, testId }: { label: string; items: SegmentItem[]; testId?: string }) {
  return (
    <nav aria-label={label} className="max-w-full overflow-x-auto" data-testid={testId}>
      <ul className={segmentListClass}>
        {items.map((item) => (
          <li key={item.key}>
            <Link
              href={item.href}
              aria-current={item.current ? "page" : undefined}
              data-testid={item.testId}
              className={segmentLinkClass(item.current)}
            >
              {item.label}
            </Link>
          </li>
        ))}
      </ul>
    </nav>
  );
}
