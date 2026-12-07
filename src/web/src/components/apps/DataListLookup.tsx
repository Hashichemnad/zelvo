"use client";

import { useId, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { primaryButton, SaveStatusLine, smallButton, useSaver } from "@/components/directory/common";
import { fieldInput } from "@/components/forms/ui";
import { useRouter } from "@/i18n/navigation";
import { postJson, putJson } from "@/lib/client-api";
import type { DataList } from "@/lib/apps";

/** A REST connector and its operations, as GET /connectors/rest/operations lists them. */
export interface RestConnectorOperations {
  id: string;
  name: string;
  active: boolean;
  operations: { key: string; name: { en: string | null; ar: string | null } }[];
}

/**
 * A data list's lookup (task X3; decision 21): its items read by the API from a GET operation of
 * an E7 REST connector and kept for the lookup's minutes, so form fields offer the other system's
 * values and answers are checked against them again at submission.
 */
export function DataListLookup({ list, connectors, csrfToken }: { list: DataList; connectors: RestConnectorOperations[]; csrfToken: string }) {
  const t = useTranslations("library.lookups");
  const locale = useLocale();
  const router = useRouter();
  const id = useId();
  const { status, run, busy } = useSaver();
  const current = list.lookup ?? null;
  const [connectorId, setConnectorId] = useState(current?.connectorId ?? "");
  const [operation, setOperation] = useState(current?.operation ?? "");
  const [itemsPath, setItemsPath] = useState(current?.itemsPath ?? "");
  const [valuePath, setValuePath] = useState(current?.valuePath ?? "id");
  const [labelPath, setLabelPath] = useState(current?.labelPath ?? "name");
  const [labelArPath, setLabelArPath] = useState(current?.labelArPath ?? "");
  const [minutes, setMinutes] = useState(String(current?.cacheMinutes ?? 15));
  const chosen = connectors.find((c) => c.id === connectorId);
  return (
    <form className="space-y-3 rounded-card border border-line p-(--space-card) bg-surface shadow-card" aria-labelledby={`${id}-heading`} onSubmit={async (e) => {
      e.preventDefault();
      if (await run(() => putJson(`/v1/data-lists/${list.id}/lookup`, {
        connectorId, operation, itemsPath: itemsPath || null, valuePath, labelPath, labelArPath: labelArPath || null, cacheMinutes: Number(minutes),
      }, csrfToken))) router.refresh();
    }}>
      <h3 id={`${id}-heading`} className="font-bold">{t("heading", { list: (locale === "ar" ? list.name.ar ?? list.name.en : list.name.en ?? list.name.ar) ?? list.key })}</h3>
      <p className="text-sm text-ink-muted">{t("help")}</p>
      {current && (
        <p role="status" className="text-sm">
          {t("state", { items: current.items })}{current.error && <span className="block text-bad" dir="auto">{current.error}</span>}
        </p>
      )}
      <div className="grid gap-3 sm:grid-cols-2">
        <label className="block space-y-1">
          <span className="block font-semibold">{t("connector")}</span>
          <select value={connectorId} onChange={(e) => { setConnectorId(e.target.value); setOperation(""); }} className={fieldInput} required>
            <option value="">{t("chooseConnector")}</option>
            {connectors.map((c) => <option key={c.id} value={c.id}>{c.name}{c.active ? "" : ` (${t("off")})`}</option>)}
          </select>
        </label>
        <label className="block space-y-1">
          <span className="block font-semibold">{t("operation")}</span>
          <select value={operation} onChange={(e) => setOperation(e.target.value)} className={fieldInput} required>
            <option value="">{t("chooseOperation")}</option>
            {(chosen?.operations ?? []).map((o) => <option key={o.key} value={o.key}>{(locale === "ar" ? o.name.ar ?? o.name.en : o.name.en ?? o.name.ar) ?? o.key}</option>)}
          </select>
        </label>
        {([["itemsPath", itemsPath, setItemsPath, false], ["valuePath", valuePath, setValuePath, true], ["labelPath", labelPath, setLabelPath, true], ["labelArPath", labelArPath, setLabelArPath, false]] as const).map(([key, value, set, required]) => (
          <label key={key} className="block space-y-1">
            <span className="block font-semibold">{t(key)}</span>
            <input value={value} onChange={(e) => set(e.target.value)} dir="ltr" maxLength={200} required={required} className={fieldInput} />
          </label>
        ))}
        <label className="block space-y-1">
          <span className="block font-semibold">{t("cacheMinutes")}</span>
          <input type="number" min={5} max={1440} value={minutes} onChange={(e) => setMinutes(e.target.value)} className={fieldInput} />
        </label>
      </div>
      <div className="flex flex-wrap gap-2">
        <button type="submit" className={primaryButton} disabled={busy || !connectorId || !operation}>{t("save")}</button>
        {current && (
          <>
            <button type="button" className={smallButton} disabled={busy} onClick={async () => {
              if (await run(() => postJson(`/v1/data-lists/${list.id}/lookup/refresh`, {}, csrfToken))) router.refresh();
            }}>{t("refresh")}</button>
            <button type="button" className={smallButton} disabled={busy} onClick={async () => {
              if (await run(() => putJson(`/v1/data-lists/${list.id}/lookup`, { clear: true }, csrfToken))) router.refresh();
            }}>{t("clear")}</button>
          </>
        )}
      </div>
      <SaveStatusLine status={status} />
    </form>
  );
}
