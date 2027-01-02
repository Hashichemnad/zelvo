"use client";

import { useState, type FormEvent } from "react";
import { useTranslations } from "next-intl";
import { BilingualInputs } from "@/components/directory/common";
import { Button, Field, Input } from "@/components/ui";
import { useRouter } from "@/i18n/navigation";
import { ApiError, postJson } from "@/lib/client-api";
import type { Runbook } from "@/lib/runbooks";
import { useRunbookError } from "./common";

const keyPattern = /^[a-z]([a-z0-9-]{0,38}[a-z0-9])?$/;

/** Key, name and description of a new runbook. */
export function NewRunbook({ csrfToken }: { csrfToken: string }) {
  const t = useTranslations("runbooks");
  const router = useRouter();
  const errorOf = useRunbookError();
  const [value, setValue] = useState({ key: "", name: { en: "", ar: "" }, description: { en: "", ar: "" } });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<{ field?: "key" | "name"; text: string } | null>(null);
  const clean = (n: { en: string; ar: string }) => ({ en: n.en.trim() || null, ar: n.ar.trim() || null });

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    if (!keyPattern.test(value.key)) return setError({ field: "key", text: t("errors.key-invalid") });
    if (!value.name.en.trim() && !value.name.ar.trim()) return setError({ field: "name", text: t("errors.name-required") });
    setBusy(true);
    try {
      const made = await postJson<Runbook>("/v1/runbooks", { key: value.key, name: clean(value.name), description: clean(value.description) }, csrfToken);
      router.push(`/runbooks/${made.id}#tab-steps`);
    } catch (e) {
      setError({ text: errorOf(e instanceof ApiError ? e.code : null) });
      setBusy(false);
    }
  }

  return (
    <form onSubmit={submit} noValidate className="max-w-2xl space-y-4">
      <Field label={t("editor.key")} hint={t("newKeyHint")} error={error?.field === "key" ? error.text : undefined} required>
        {(control) => <Input {...control} dir="ltr" maxLength={40} value={value.key} onChange={(e) => setValue({ ...value, key: e.target.value.trim().toLowerCase() })} />}
      </Field>
      <BilingualInputs id="runbook-name" label={t("name")} en={value.name.en} ar={value.name.ar} maxLength={150} onChange={(name) => setValue({ ...value, name })} />
      <BilingualInputs id="runbook-description" label={t("description")} en={value.description.en} ar={value.description.ar} maxLength={2000} onChange={(description) => setValue({ ...value, description })} />
      {error && error.field !== "key" && <p role="alert" className="text-bad">{error.text}</p>}
      <Button type="submit" disabled={busy}>{t("create")}</Button>
    </form>
  );
}
