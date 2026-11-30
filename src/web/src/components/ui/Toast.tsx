"use client";

import { CircleAlert, CircleCheck, Info, X } from "lucide-react";
import { createContext, useCallback, useContext, useMemo, useRef, useState, type ReactNode } from "react";
import { useTranslations } from "next-intl";

export type ToastTone = "ok" | "bad" | "info";

interface ToastItem {
  id: number;
  tone: ToastTone;
  message: string;
}

interface ToastApi {
  show: (toast: { tone?: ToastTone; message: string }) => void;
}

const ToastContext = createContext<ToastApi>({ show: () => undefined });

/** Shows a short message (UI-2). Outside a ToastProvider it does nothing. */
export function useToast(): ToastApi {
  return useContext(ToastContext);
}

const icons = { ok: CircleCheck, bad: CircleAlert, info: Info } as const;

/**
 * Toasts (UI-2): short confirmations and failures in the page's corner (the inline end), read out
 * by a polite live region (an assertive one for failures). They stay until closed or for eight
 * seconds (WCAG 2.2.1: long enough, and closable by keyboard); nothing important is only a toast.
 */
export function ToastProvider({ children }: { children: ReactNode }) {
  const t = useTranslations("ui");
  const [items, setItems] = useState<ToastItem[]>([]);
  const next = useRef(1);
  const dismiss = useCallback((id: number) => setItems((list) => list.filter((i) => i.id !== id)), []);
  const show = useCallback((toast: { tone?: ToastTone; message: string }) => {
    const id = next.current++;
    setItems((list) => [...list.slice(-3), { id, tone: toast.tone ?? "info", message: toast.message }]);
    window.setTimeout(() => dismiss(id), 8000);
  }, [dismiss]);
  const api = useMemo(() => ({ show }), [show]);
  const region = (tone: "polite" | "assertive", list: ToastItem[]) => (
    <div aria-live={tone} role={tone === "assertive" ? "alert" : "status"} className="contents">
      {list.map((item) => {
        const Icon = icons[item.tone];
        return (
          <div key={item.id} className="pointer-events-auto flex items-start gap-3 rounded-card border border-line bg-surface p-3 text-sm text-ink shadow-raised" data-testid="toast">
            <Icon aria-hidden="true" className={`mt-0.5 size-5 shrink-0 ${item.tone === "ok" ? "text-ok" : item.tone === "bad" ? "text-bad" : "text-brand"}`} />
            <p className="flex-1">{item.message}</p>
            <button type="button" onClick={() => dismiss(item.id)} className="rounded-control p-0.5 text-ink-muted hover:text-ink">
              <X aria-hidden="true" className="size-4" />
              <span className="sr-only">{t("close")}</span>
            </button>
          </div>
        );
      })}
    </div>
  );
  return (
    <ToastContext.Provider value={api}>
      {children}
      <div className="pointer-events-none fixed bottom-4 end-4 z-50 flex w-[min(24rem,calc(100vw-2rem))] flex-col gap-2">
        {region("polite", items.filter((i) => i.tone !== "bad"))}
        {region("assertive", items.filter((i) => i.tone === "bad"))}
      </div>
    </ToastContext.Provider>
  );
}
