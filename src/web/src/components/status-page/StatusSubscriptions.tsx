"use client";

import { useEffect, useId, useRef, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { inputClass, primaryButton } from "@/components/directory/common";
import { Link } from "@/i18n/navigation";
import type { Locale } from "@/i18n/routing";
import { ApiError, postJson } from "@/lib/client-api";
import { textOf } from "@/lib/directory";
import type { Bilingual, SubscriptionChannel } from "@/lib/status-page";

type Stage = { kind: "form" } | { kind: "link" } | { kind: "code"; id: string } | { kind: "done" };

function problemText(t: (key: string) => string, error: unknown): string {
  if (error instanceof ApiError) {
    if (error.rateLimited) return t("rateLimited");
    if (error.code === "channel-unavailable") return t("channelUnavailable");
    if (error.code === "privacy-notice-required") return t("privacyRequired");
    if (error.status === 400) return t("invalid");
    if (error.code === "subscription-not-found") return t("wrongCode");
  }
  return t("failed");
}

/**
 * Subscribing to the status page (module 26, task N4; decision 8): by email (a link to confirm),
 * SMS or WhatsApp (a code to confirm) when the tenant offers them, for all services or chosen
 * ones, in the page's language, with the privacy notice accepted (F5).
 */
export function StatusSubscribeForm({ channels, components, privacyNotice, signedIn, csrfToken }: {
  channels: SubscriptionChannel[];
  components: { id: string; name: Bilingual }[];
  /** A privacy notice is published: visitors accept it first. */
  privacyNotice: boolean;
  signedIn: boolean;
  csrfToken: string;
}) {
  const t = useTranslations("statusPage.subscribe");
  const locale = useLocale() as Locale;
  const id = useId();
  const [channel, setChannel] = useState<SubscriptionChannel>("Email");
  const [address, setAddress] = useState("");
  const [chosen, setChosen] = useState<string[]>([]);
  const [accepted, setAccepted] = useState(false);
  const [code, setCode] = useState("");
  const [stage, setStage] = useState<Stage>({ kind: "form" });
  const [message, setMessage] = useState("");
  const [busy, setBusy] = useState(false);

  async function subscribe(event: React.FormEvent) {
    event.preventDefault();
    setBusy(true);
    setMessage("");
    try {
      const asked = await postJson<{ subscriptionId: string; confirmWith: "link" | "code" }>("/v1/public/status/subscriptions", {
        channel, address: address.trim() || null, language: locale, componentIds: chosen, privacyNoticeAccepted: accepted,
      }, csrfToken);
      setStage(asked.confirmWith === "link" ? { kind: "link" } : { kind: "code", id: asked.subscriptionId });
    } catch (error) {
      setMessage(problemText(t, error));
    } finally {
      setBusy(false);
    }
  }

  async function confirm(event: React.FormEvent, subscriptionId: string) {
    event.preventDefault();
    setBusy(true);
    setMessage("");
    try {
      await postJson("/v1/public/status/subscriptions/confirm", { subscriptionId, code: code.trim() }, csrfToken);
      setStage({ kind: "done" });
    } catch (error) {
      setMessage(problemText(t, error));
    } finally {
      setBusy(false);
    }
  }

  return (
    <section id="subscribe" aria-labelledby={`${id}-heading`} className="space-y-3 rounded-card border border-line bg-surface p-(--space-card) text-ink shadow-card" data-testid="status-subscribe">
      <h2 id={`${id}-heading`} className="text-xl font-bold">{t("heading")}</h2>
      {stage.kind === "link" && <p role="status" className="text-ok">{t("checkEmail")}</p>}
      {stage.kind === "done" && <p role="status" className="text-ok">{t("confirmed")}</p>}
      {stage.kind === "code" && (
        <form className="space-y-2" onSubmit={(e) => void confirm(e, stage.id)}>
          <p>{t("codeSent")}</p>
          <label className="block space-y-1"><span className="block font-semibold">{t("code")}</span>
            <input className={`${inputClass} w-40`} inputMode="numeric" autoComplete="one-time-code" maxLength={6} dir="ltr" value={code} onChange={(e) => setCode(e.target.value)} /></label>
          <button type="submit" className={primaryButton} disabled={busy || code.trim().length !== 6}>{t("confirm")}</button>
        </form>
      )}
      {stage.kind === "form" && (
        <form className="space-y-3" onSubmit={(e) => void subscribe(e)}>
          <p>{t("intro")}</p>
          {channels.length > 1 && (
            <fieldset className="space-y-1">
              <legend className="font-semibold">{t("channel")}</legend>
              {channels.map((c) => (
                <label key={c} className="me-4 inline-flex items-center gap-2">
                  <input type="radio" name={`${id}-channel`} checked={channel === c} onChange={() => setChannel(c)} />{t(`channels.${c}`)}
                </label>
              ))}
            </fieldset>
          )}
          <label className="block space-y-1">
            <span className="block font-semibold">{channel === "Email" ? t("email") : t("phone")}</span>
            <input className={inputClass} type={channel === "Email" ? "email" : "tel"} autoComplete={channel === "Email" ? "email" : "tel"} dir="ltr"
              required={!(signedIn && channel === "Email")} maxLength={254} value={address} onChange={(e) => setAddress(e.target.value)}
              aria-describedby={signedIn && channel === "Email" ? `${id}-own` : undefined} />
            {signedIn && channel === "Email" && <span id={`${id}-own`} className="block text-sm text-ink-muted">{t("ownEmail")}</span>}
          </label>
          {components.length > 1 && (
            <fieldset className="space-y-1">
              <legend className="font-semibold">{t("services")}</legend>
              <p className="text-sm text-ink-muted">{t("servicesHint")}</p>
              {components.map((c) => (
                <label key={c.id} className="flex items-center gap-2">
                  <input type="checkbox" checked={chosen.includes(c.id)} onChange={(e) => setChosen(e.target.checked ? [...chosen, c.id] : chosen.filter((x) => x !== c.id))} />
                  <bdi dir="auto">{textOf(c.name, locale)}</bdi>
                </label>
              ))}
            </fieldset>
          )}
          {privacyNotice && !signedIn && (
            <label className="flex items-start gap-2">
              <input type="checkbox" className="mt-1" checked={accepted} onChange={(e) => setAccepted(e.target.checked)} required />
              <span>{t.rich("privacy", { link: (chunks) => <Link href="/privacy" className="font-semibold text-brand underline">{chunks}</Link> })}</span>
            </label>
          )}
          <button type="submit" className={primaryButton} disabled={busy}>{t("subscribe")}</button>
        </form>
      )}
      <p role="alert" className="text-bad">{message}</p>
    </section>
  );
}

/** One click on a link from a message: confirm a subscription or unsubscribe (no sign-in). */
export function StatusSubscriptionAction({ action, token }: { action: "confirm" | "unsubscribe"; token: string }) {
  const t = useTranslations("statusPage.subscribe");
  const [state, setState] = useState<"idle" | "busy" | "done" | "failed">("idle");
  const result = useRef<HTMLParagraphElement>(null);
  useEffect(() => {
    if (state === "done" || state === "failed") result.current?.focus();
  }, [state]);
  async function run() {
    setState("busy");
    try {
      await postJson(`/v1/public/status/subscriptions/${action}`, { token }, "");
      setState("done");
    } catch {
      setState("failed");
    }
  }
  if (state === "done" || state === "failed") {
    return (
      <p ref={result} tabIndex={-1} role="status" className={state === "done" ? "text-ok" : "text-bad"}>
        {state === "done" ? t(action === "confirm" ? "confirmed" : "unsubscribed") : t(action === "confirm" ? "linkFailed" : "failed")}
      </p>
    );
  }
  return (
    <button type="button" className={primaryButton} disabled={state === "busy" || !/^[0-9a-f]{64}$/.test(token)} onClick={() => void run()} data-testid={`status-${action}`}>
      {t(action === "confirm" ? "confirmButton" : "unsubscribeButton")}
    </button>
  );
}
