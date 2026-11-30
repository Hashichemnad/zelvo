/**
 * Shared classes of the form builder and the forms people fill (task C1), on the theme's tokens
 * (UI redesign task U3: the form pattern of the portal; the same shapes as `components/ui`).
 */
export const fieldInput =
  "w-full rounded-control border border-line bg-surface px-3 py-2 text-ink placeholder:text-ink-muted focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand aria-[invalid=true]:border-bad read-only:bg-surface-muted disabled:bg-surface-muted";
export const fieldButton =
  "rounded-control border border-line bg-surface px-3 py-1.5 text-sm font-semibold text-ink transition duration-(--motion-duration) hover:bg-surface-muted focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-60";
export const primaryAction =
  "rounded-control border border-transparent bg-brand px-4 py-2 font-semibold text-on-brand transition duration-(--motion-duration) hover:brightness-110 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand disabled:opacity-60";
/** A section of a form people fill (the form pattern): a card on the theme's surface. */
export const formSection = "space-y-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card";
