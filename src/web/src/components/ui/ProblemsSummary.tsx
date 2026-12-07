"use client";

import { AlertTriangle } from "lucide-react";
import { useEffect, useRef } from "react";
import { useTranslations } from "next-intl";
import { ApiError } from "@/lib/client-api";

export interface Problem {
  /** The field's name or another stable key. */
  key: string;
  message: string;
  /** The field the problem is about (`#id`), to jump to it. */
  href?: string;
  /** Messages from the API are in English; they are marked so screen readers read them right. */
  lang?: string;
}

/** The problems of the API's `validation-failed` answer (`errors: {field: [messages]}`), if any. */
export function problemsFrom(error: unknown): Problem[] {
  if (!(error instanceof ApiError)) return [];
  const errors = error.details.errors;
  if (!errors || typeof errors !== "object") return [];
  return Object.entries(errors as Record<string, unknown>).flatMap(([field, messages]) =>
    (Array.isArray(messages) ? messages : [messages]).filter((m): m is string => typeof m === "string").map((message) => ({ key: field, message, lang: "en" })),
  );
}

/**
 * The problems summary of a form (task U4, UI-2; WCAG 3.3.1): after a refused save, a box at the
 * top of the form that takes focus, says how many problems there are and lists each, with links
 * to the fields when the form knows them.
 */
export function ProblemsSummary({ problems, title }: { problems: Problem[]; title?: string }) {
  const t = useTranslations("ui.problems");
  const box = useRef<HTMLDivElement>(null);
  const signature = problems.map((p) => `${p.key}:${p.message}`).join("|");
  useEffect(() => {
    if (signature) box.current?.focus();
  }, [signature]);
  if (problems.length === 0) return null;
  return (
    <div ref={box} tabIndex={-1} role="alert" className="rounded-card border-2 border-bad bg-surface p-(--space-card) text-ink" data-testid="problems-summary">
      <p className="flex items-center gap-2 font-semibold text-bad">
        <AlertTriangle aria-hidden="true" className="size-5 shrink-0" />
        {title ?? t("title", { count: problems.length })}
      </p>
      <ul className="mt-2 list-disc space-y-1 ps-6 text-sm">
        {problems.map((p, i) => (
          <li key={`${p.key}-${i}`}>
            {p.href ? <a href={p.href} className="font-semibold text-brand underline underline-offset-4">{p.key}</a> : <span className="font-semibold" dir="auto">{p.key}</span>}
            {": "}
            <span lang={p.lang} dir={p.lang === "en" ? "ltr" : undefined}>{p.message}</span>
          </li>
        ))}
      </ul>
    </div>
  );
}
