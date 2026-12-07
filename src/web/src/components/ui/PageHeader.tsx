import { ArrowLeft } from "lucide-react";
import type { ReactNode } from "react";
import { Link } from "@/i18n/navigation";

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
  /** A link back to where the page belongs (task U5), above the title; its arrow follows the reading direction. */
  back?: { href: string; label: ReactNode };
}

/** The page's heading row (UI-2): one h1, optional number, description, chips and actions. */
export function PageHeader({ title, description, eyebrow, actions, meta, titleId, back }: PageHeaderProps) {
  return (
    <div className="mb-(--space-gap) flex flex-wrap items-start justify-between gap-4" data-testid="page-header">
      <div className="min-w-0 space-y-1">
        {back && (
          <Link href={back.href} className="inline-flex items-center gap-1 text-sm font-semibold text-brand underline-offset-4 hover:underline" data-testid="page-back">
            <ArrowLeft aria-hidden="true" className="size-4 rtl:rotate-180" />
            {back.label}
          </Link>
        )}
        {eyebrow && <p className="font-mono text-sm text-ink-muted" dir="ltr">{eyebrow}</p>}
        <h1 id={titleId} className="text-2xl font-bold text-ink md:text-3xl">{title}</h1>
        {description && <p className="max-w-3xl text-ink-muted">{description}</p>}
        {meta && <div className="flex flex-wrap items-center gap-2 pt-1">{meta}</div>}
      </div>
      {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
    </div>
  );
}
