"use client";

import { useEffect, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";
import type { Locale } from "@/i18n/routing";
import { ApiError, getJson, postJson } from "@/lib/client-api";
import { textOf } from "@/lib/directory";
import { statusTone, type PortalOutage } from "@/lib/status-page";
import { TriangleAlert } from "lucide-react";
import { buttonClass } from "@/components/ui";

/**
 * The portal's outage notice (module 26, task N3): active outages shown before a ticket is raised.
 * Signed-in people say "I am affected too" (decision 9) and join the major incident as a child
 * incident, so they receive its updates; visitors are pointed to sign in and to the status page.
 */
export function OutageNotice({ outages: initial, csrfToken, signInHref, categoryId }: {
  outages: PortalOutage[];
  /** Signed in: the session's CSRF token; visitors: null. */
  csrfToken: string | null;
  signInHref?: string;
  /** Report an incident: only outages matching the chosen category (all while none is chosen). */
  categoryId?: string;
}) {
  const t = useTranslations("statusPage.outages");
  const tStates = useTranslations("statusPage.states");
  const locale = useLocale() as Locale;
  const [outages, setOutages] = useState(initial);
  const [busy, setBusy] = useState<string | null>(null);
  const [message, setMessage] = useState<{ ok: boolean; text: string } | null>(null);

  useEffect(() => {
    if (categoryId === undefined) return;
    let cancelled = false;
    const query = categoryId ? `?categoryId=${encodeURIComponent(categoryId)}` : "";
    getJson<PortalOutage[]>(`/v1/portal/outages${query}`).then((found) => {
      if (!cancelled) setOutages(found);
    }).catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [categoryId]);

  async function join(outage: PortalOutage) {
    if (!csrfToken) return;
    setBusy(outage.id);
    try {
      const joined = await postJson<{ number: string; created: boolean }>(`/v1/portal/outages/${outage.id}/affected`, {}, csrfToken);
      setOutages(outages.map((o) => (o.id === outage.id ? { ...o, joinedNumber: joined.number } : o)));
      setMessage({ ok: true, text: t("joined", { number: joined.number }) });
    } catch (error) {
      setMessage({ ok: false, text: error instanceof ApiError && error.code === "cannot-join" ? t("cannotJoin") : t("failed") });
    } finally {
      setBusy(null);
    }
  }

  if (outages.length === 0) {
    return message ? <p role="status" className={message.ok ? "text-ok" : "text-bad"}>{message.text}</p> : null;
  }

  return (
    <section aria-labelledby="outages-heading" className="space-y-3 rounded-card border border-line border-s-4 border-s-warn bg-surface p-(--space-card) text-ink shadow-card" data-testid="outage-notice">
      <h2 id="outages-heading" className="flex items-center gap-2 text-lg font-bold"><TriangleAlert aria-hidden="true" className="size-5 text-warn" />{t("heading")}</h2>
      <p>{t("intro")}</p>
      <ul className="space-y-3">
        {outages.map((o) => (
          <li key={o.id} className="space-y-1 border-t border-line pt-3 first:border-t-0 first:pt-0" data-testid="outage">
            <p className="font-semibold">
              <bdi dir="auto">{textOf(o.title, locale)}</bdi>{" "}
              <span className={`ms-1 rounded border px-1 text-sm ${statusTone(o.impact)}`}>{tStates(o.state)}</span>
            </p>
            {o.components.length > 0 && <p className="text-sm text-ink-muted">{o.components.map((c) => textOf(c, locale)).join(locale === "ar" ? "، " : ", ")}</p>}
            {o.latestUpdate && <p className="text-sm" dir="auto">{textOf(o.latestUpdate, locale)}</p>}
            {o.joinedNumber ? (
              <p className="text-sm text-ok">{t("alreadyJoined", { number: o.joinedNumber })}</p>
            ) : o.canJoin ? (
              <button type="button" className={buttonClass("secondary", "sm")}
                disabled={busy !== null} onClick={() => void join(o)} data-testid="affected-too">
                {busy === o.id ? t("joining") : t("affected")}
              </button>
            ) : !csrfToken && signInHref && o.kind === "Incident" ? (
              <p className="flex flex-wrap gap-4 text-sm">
                <a href={signInHref} className="font-semibold text-brand underline">{t("signInToJoin")}</a>
                {/* Task N4 (decision 9): visitors are offered a subscription instead. */}
                <Link href="/status#subscribe" className="font-semibold text-brand underline">{t("subscribe")}</Link>
              </p>
            ) : null}
          </li>
        ))}
      </ul>
      <p><Link href="/status" className="font-semibold text-brand underline">{t("statusPage")}</Link></p>
      <p role="status" className={message?.ok ? "text-ok" : "text-bad"}>{message?.text ?? ""}</p>
    </section>
  );
}
