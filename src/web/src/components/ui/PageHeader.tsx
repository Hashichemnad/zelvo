import type { ReactNode } from "react";

export interface PageHeaderProps {
  title: ReactNode;
  /** A short line under the title. */
  description?: ReactNode;
  /** A number or status shown before the title (record pages: `INC-000123`). */
  eyebrow?: ReactNode;
  /** Buttons and links at the inline end. */
  actions?: ReactNode;
  /** Chips under the title (state, priority, SLA). */
  meta?: ReactNode;
  /** The heading's id, for sections labelled by it. */
  titleId?: string;
}

/** The page's heading row (UI-2): one h1, optional number, description, chips and actions. */
export function PageHeader({ title, description, eyebrow, actions, meta, titleId }: PageHeaderProps) {
  return (
    <div className="mb-(--space-gap) flex flex-wrap items-start justify-between gap-4" data-testid="page-header">
      <div className="min-w-0 space-y-1">
        {eyebrow && <p className="font-mono text-sm text-ink-muted" dir="ltr">{eyebrow}</p>}
        <h1 id={titleId} className="text-2xl font-bold text-ink md:text-3xl">{title}</h1>
        {description && <p className="max-w-3xl text-ink-muted">{description}</p>}
        {meta && <div className="flex flex-wrap items-center gap-2 pt-1">{meta}</div>}
      </div>
      {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
    </div>
  );
}
