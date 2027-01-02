import { SlidersHorizontal } from "lucide-react";
import type { ReactNode } from "react";
import { useTranslations } from "next-intl";
import { ClientFilter } from "@/components/clients/ClientFilter";
import { Link } from "@/i18n/navigation";
import { buttonClass } from "./Button";

/**
 * A list's filters in a panel (task U2): a disclosure ("Filters", with the number in use) that
 * holds a GET form, so filtering works without scripts and every filtered list has its own
 * address. Open by default, so the filters are one look away; the person can fold it away.
 * `keep` carries values the form does not show (the sort order, a saved view) through a submit.
 */
export function FilterPanel({ label, active, clearHref, keep = {}, children, open = true }: {
  /** The form's accessible name ("Filter the incidents"). */
  label: string;
  /** How many filters are in use now. */
  active: number;
  /** The list without filters (keeping the sort). */
  clearHref: string;
  keep?: Record<string, string | undefined>;
  children: ReactNode;
  open?: boolean;
}) {
  const t = useTranslations("ui.filters");
  return (
    <details open={open} className="group rounded-card border border-line bg-surface shadow-card" data-testid="filter-panel">
      <summary className="flex cursor-pointer list-none items-center gap-2 px-(--space-card) py-2.5 font-semibold text-ink [&::-webkit-details-marker]:hidden">
        <SlidersHorizontal aria-hidden="true" className="size-4 text-ink-muted" />
        {t("title")}
        {active > 0 && <span className="rounded-pill bg-brand-soft px-2 text-xs text-brand">{t("active", { count: active })}</span>}
        <span className="ms-auto text-sm font-normal text-ink-muted group-open:hidden">{t("show")}</span>
        <span className="ms-auto hidden text-sm font-normal text-ink-muted group-open:inline">{t("hide")}</span>
      </summary>
      <form method="get" aria-label={label} className="flex flex-wrap items-end gap-3 border-t border-line px-(--space-card) py-3">
        {Object.entries(keep).map(([name, value]) => value ? <input key={name} type="hidden" name={name} value={value} /> : null)}
        <ClientFilter />
        {children}
        <div className="flex items-center gap-2 pb-0.5">
          <button type="submit" className={buttonClass("primary", "sm")}>{t("apply")}</button>
          {active > 0 && <Link href={clearHref} className={buttonClass("ghost", "sm")}>{t("clear")}</Link>}
        </div>
      </form>
    </details>
  );
}

export const filterControlClass =
  "rounded-control border border-line bg-surface px-3 py-1.5 text-ink focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand";

/** A labelled select in a filter panel. */
export function FilterSelect({ label, name, value, children }: { label: ReactNode; name: string; value: string | undefined; children: ReactNode }) {
  return (
    <label className="space-y-1 text-sm">
      <span className="block font-semibold text-ink">{label}</span>
      <select name={name} defaultValue={value ?? ""} className={`${filterControlClass} max-w-[16rem]`}>{children}</select>
    </label>
  );
}

/** A labelled text box in a filter panel. */
export function FilterInput({ label, name, value, type = "search", placeholder, maxLength = 200 }: { label: ReactNode; name: string; value: string | undefined; type?: string; placeholder?: string; maxLength?: number }) {
  return (
    <label className="space-y-1 text-sm">
      <span className="block font-semibold text-ink">{label}</span>
      <input type={type} name={name} defaultValue={value ?? ""} placeholder={placeholder} maxLength={maxLength} dir="auto" className={`${filterControlClass} w-48 max-w-full`} />
    </label>
  );
}

/** A tick box in a filter panel. */
export function FilterCheck({ label, name, checked, value = "true" }: { label: ReactNode; name: string; checked: boolean; value?: string }) {
  return (
    <label className="flex items-center gap-2 pb-1.5 text-sm text-ink">
      <input type="checkbox" name={name} value={value} defaultChecked={checked} />
      {label}
    </label>
  );
}
