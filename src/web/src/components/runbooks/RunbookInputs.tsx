"use client";

import { useLocale, useTranslations } from "next-intl";
import { Localized } from "@/components/directory/common";
import { fieldInput } from "@/components/forms/ui";
import type { Locale } from "@/i18n/routing";
import type { RunbookInput } from "@/lib/runbooks";

/** The values a run or a dry run is given, one field per input of the runbook. */
export function RunbookInputFields({ inputs, values, onChange }: { inputs: RunbookInput[]; values: Record<string, string>; onChange: (values: Record<string, string>) => void }) {
  const t = useTranslations("runbooks");
  const locale = useLocale() as Locale;
  return inputs.map((input) => (
    <label key={input.key} className={input.type === "Boolean" ? "flex items-center gap-2" : "block space-y-1"}>
      {input.type === "Boolean" && (
        <input type="checkbox" className="size-5" checked={values[input.key] === "true"} onChange={(e) => onChange({ ...values, [input.key]: String(e.target.checked) })} />
      )}
      <span className="font-semibold">
        <Localized text={{ en: input.label.en ?? null, ar: input.label.ar ?? null }} locale={locale} />{input.required && <> <span className="font-normal">{t("required")}</span></>}
      </span>
      {input.type !== "Boolean" && (
        <input className={fieldInput} dir="auto" value={values[input.key] ?? ""} maxLength={2000} required={input.required}
          inputMode={input.type === "Number" ? "decimal" : undefined} onChange={(e) => onChange({ ...values, [input.key]: e.target.value })} />
      )}
    </label>
  ));
}
