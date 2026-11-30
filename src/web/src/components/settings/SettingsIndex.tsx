"use client";

import { Search, X } from "lucide-react";
import { useId, useMemo, useState } from "react";
import { useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";
import { fold } from "@/components/shell/CommandPalette";
import type { SettingsCategory } from "@/lib/settings-sections";

export interface SettingsIndexCategory {
  key: SettingsCategory;
  title: string;
  description: string;
  sections: { key: string; href: string; title: string; description: string; /** The name in the other language, also searched. */ other: string }[];
}

/**
 * The searchable settings index (task U4, UI-1): every section the person may open, grouped by
 * the Administration area's categories; typing narrows it in either language (Arabic letter forms
 * and diacritics folded) and a polite status says how many match.
 */
export function SettingsIndex({ categories }: { categories: SettingsIndexCategory[] }) {
  const t = useTranslations("settings.index");
  const id = useId();
  const [query, setQuery] = useState("");
  const q = fold(query.trim());
  const shown = useMemo(
    () => categories
      .map((c) => ({ ...c, sections: q === "" ? c.sections : c.sections.filter((s) => [s.title, s.description, s.other, c.title].some((x) => fold(x).includes(q))) }))
      .filter((c) => c.sections.length > 0),
    [categories, q],
  );
  const count = shown.reduce((n, c) => n + c.sections.length, 0);

  return (
    <div className="space-y-(--space-gap)">
      <div className="max-w-xl space-y-1" role="search">
        <label htmlFor={`${id}-q`} className="block font-semibold">{t("search")}</label>
        <div className="flex items-center gap-2 rounded-control border border-line bg-surface px-3 focus-within:outline-2 focus-within:outline-offset-2 focus-within:outline-brand">
          <Search aria-hidden="true" className="size-4 shrink-0 text-ink-muted" />
          <input
            id={`${id}-q`}
            type="search"
            value={query}
            onChange={(e) => setQuery(e.target.value.slice(0, 100))}
            aria-describedby={`${id}-hint`}
            className="h-10 w-full bg-transparent text-ink outline-none placeholder:text-ink-muted"
            data-testid="settings-search"
          />
          {query && (
            <button type="button" onClick={() => setQuery("")} className="rounded-control p-1 text-ink-muted hover:text-ink">
              <X aria-hidden="true" className="size-4" />
              <span className="sr-only">{t("clear")}</span>
            </button>
          )}
        </div>
        <p id={`${id}-hint`} className="text-sm text-ink-muted">{t("searchHint")}</p>
        <p role="status" aria-live="polite" className="text-sm text-ink-muted" data-testid="settings-search-count">{q ? t("results", { count }) : ""}</p>
      </div>
      {shown.length === 0 ? (
        <p className="rounded-card border border-line bg-surface p-(--space-card) text-ink-muted">{t("none")}</p>
      ) : (
        <div className="grid gap-(--space-gap) lg:grid-cols-2">
          {shown.map((c) => (
            <section key={c.key} id={`settings-${c.key}`} aria-labelledby={`${id}-${c.key}`} className="scroll-mt-24 rounded-card border border-line bg-surface text-ink shadow-card" data-testid={`settings-category-${c.key}`}>
              <div className="border-b border-line px-(--space-card) py-3">
                <h2 id={`${id}-${c.key}`} className="text-base font-semibold">{c.title}</h2>
                <p className="text-sm text-ink-muted">{c.description}</p>
              </div>
              <ul className="divide-y divide-line">
                {c.sections.map((s) => (
                  <li key={s.key} className="px-(--space-card) py-(--space-row)">
                    <Link href={s.href} className="font-semibold text-brand underline-offset-4 hover:underline" data-testid={`settings-link-${s.key}`}>{s.title}</Link>
                    <p className="text-sm text-ink-muted">{s.description}</p>
                  </li>
                ))}
              </ul>
            </section>
          ))}
        </div>
      )}
    </div>
  );
}
