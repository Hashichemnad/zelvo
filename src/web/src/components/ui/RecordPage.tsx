import { ArrowLeft } from "lucide-react";
import type { ReactNode } from "react";
import type { ClientKind } from "@/lib/clients";
import { ClientChip } from "@/components/clients/ClientChip";
import { Link } from "@/i18n/navigation";

/**
 * The record page pattern (task U2, UI-2) shared by incidents, service requests, problems,
 * changes, custom records and configuration items: a summary header (back to the list, number,
 * title, chips for state, priority and SLA, actions), the record's tabs in the main column and a
 * side panel (the customer, configuration items, the AI assistant). On narrow screens the side
 * panel follows the main column.
 */
export function RecordHeader({ backHref, backLabel, number, title, chips, actions, headingId = "record-heading", summary, client }: {
  backHref: string;
  backLabel: string;
  /** The record's number (`INC-000123`), shown left to right in both languages. */
  number: ReactNode;
  title: ReactNode;
  /** State, priority, SLA and similar badges. */
  chips?: ReactNode;
  /** Buttons and links at the inline end (PDF, open in the workspace, start a review). */
  actions?: ReactNode;
  headingId?: string;
  /** A line or two under the chips (the description, the service). */
  summary?: ReactNode;
  /** Task T1: whose record it is, shown with the chips in organisations that serve clients. */
  client?: { kind: ClientKind; id: string };
}) {
  return (
    <header className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) shadow-card" data-testid="record-header">
      <Link href={backHref} className="inline-flex items-center gap-1 text-sm font-semibold text-brand underline-offset-4 hover:underline">
        <ArrowLeft aria-hidden="true" className="size-4 rtl:rotate-180" />
        {backLabel}
      </Link>
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div className="min-w-0 space-y-1.5">
          <p className="font-mono text-sm text-ink-muted" dir="ltr" data-testid="record-number">{number}</p>
          <h1 id={headingId} className="text-2xl font-bold text-ink md:text-3xl" dir="auto">{title}</h1>
          {(chips || client) && <div className="flex flex-wrap items-center gap-2 pt-1" data-testid="record-chips">{chips}{client && <ClientChip kind={client.kind} id={client.id} />}</div>}
          {summary && <div className="max-w-3xl pt-1 text-ink-muted">{summary}</div>}
        </div>
        {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
      </div>
    </header>
  );
}

/** The main column and the side panel of a record page. */
export function RecordLayout({ main, side, sideLabel, labelledBy = "record-heading" }: { main: ReactNode; side?: ReactNode; sideLabel: string; labelledBy?: string }) {
  return (
    <div className={side ? "grid grid-cols-1 gap-(--space-gap) xl:grid-cols-[minmax(0,1fr)_22rem]" : ""}>
      <div className="min-w-0 space-y-(--space-gap)" aria-labelledby={labelledBy}>{main}</div>
      {side && (
        <aside aria-label={sideLabel} className="min-w-0 space-y-(--space-gap)" data-testid="record-side">
          {side}
        </aside>
      )}
    </div>
  );
}

/** A panel of the side column: a card with a small heading. Panels that bring their own heading pass none. */
export function SidePanel({ title, id, children }: { title?: ReactNode; id?: string; children: ReactNode }) {
  return (
    <section aria-labelledby={title ? id : undefined} className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card">
      {title && <h2 id={id} className="text-base font-semibold">{title}</h2>}
      {children}
    </section>
  );
}

/** A label and value in a record's summary grid. */
export function Fact({ label, children }: { label: ReactNode; children: ReactNode }) {
  return (
    <div className="min-w-0">
      <dt className="text-xs font-semibold uppercase tracking-wide text-ink-muted">{label}</dt>
      <dd className="mt-0.5 text-ink">{children}</dd>
    </div>
  );
}
