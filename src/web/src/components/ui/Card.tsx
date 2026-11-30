import type { HTMLAttributes, ReactNode } from "react";

/** A card (UI-2): the theme's surface, line, radius and shadow. */
export function Card({ className = "", children, ...rest }: HTMLAttributes<HTMLDivElement>) {
  return (
    <div className={`rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card ${className}`} {...rest}>
      {children}
    </div>
  );
}

/** A card with a heading row: title (a heading of the given level) and optional actions. */
export function SectionCard({ title, level = 2, actions, children, className = "", id }: { title: ReactNode; level?: 2 | 3; actions?: ReactNode; children: ReactNode; className?: string; id?: string }) {
  const Heading = level === 2 ? "h2" : "h3";
  return (
    <section aria-labelledby={id} className={`rounded-card border border-line bg-surface text-ink shadow-card ${className}`}>
      <div className="flex flex-wrap items-center justify-between gap-2 border-b border-line px-(--space-card) py-3">
        <Heading id={id} className="text-base font-semibold">{title}</Heading>
        {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
      </div>
      <div className="p-(--space-card)">{children}</div>
    </section>
  );
}
