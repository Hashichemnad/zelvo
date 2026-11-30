import { Inbox } from "lucide-react";
import type { ReactNode } from "react";

/** What a list or panel shows when it has nothing (UI-2): an icon, a sentence and an optional next step. */
export function EmptyState({ title, description, action, icon }: { title: ReactNode; description?: ReactNode; action?: ReactNode; icon?: ReactNode }) {
  return (
    <div className="flex flex-col items-center gap-2 rounded-card border border-dashed border-line bg-surface px-6 py-10 text-center" data-testid="empty-state">
      <span aria-hidden="true" className="grid size-12 place-items-center rounded-pill bg-surface-muted text-ink-muted">
        {icon ?? <Inbox className="size-6" />}
      </span>
      <p className="font-semibold text-ink">{title}</p>
      {description && <p className="max-w-md text-sm text-ink-muted">{description}</p>}
      {action && <div className="pt-2">{action}</div>}
    </div>
  );
}
