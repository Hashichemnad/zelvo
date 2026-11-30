"use client";

import { createContext, useCallback, useContext, useRef, useState, type ReactNode } from "react";
import { useTranslations } from "next-intl";
import { ConfirmDialog } from "./Dialog";

export interface ConfirmOptions {
  /** What is about to happen, as the button said it ("Delete Finance"). Defaults to "Delete this?". */
  title?: ReactNode;
  /** Defaults to "This cannot be undone." */
  description?: ReactNode;
  /** Defaults to the title when it is text, else "Delete". */
  confirmLabel?: string;
  /** Red button: for deleting, removing and other destructive actions (the default). */
  danger?: boolean;
}

type Confirm = (options?: ConfirmOptions) => Promise<boolean>;

const ConfirmContext = createContext<Confirm | null>(null);

/**
 * Zelvo's own dialog before destructive actions (task U4, UI-2), instead of the browser's:
 * focus moves into it, the safe choice comes first and has focus, Escape cancels, focus returns.
 * One provider in the app's layout; components call `useConfirm()`.
 */
export function ConfirmProvider({ children }: { children: ReactNode }) {
  const t = useTranslations("ui.confirm");
  const [options, setOptions] = useState<ConfirmOptions | null>(null);
  const resolver = useRef<((value: boolean) => void) | null>(null);

  const confirm = useCallback<Confirm>((next = {}) => {
    resolver.current?.(false);
    setOptions(next);
    return new Promise<boolean>((resolve) => {
      resolver.current = resolve;
    });
  }, []);

  const settle = (value: boolean) => {
    resolver.current?.(value);
    resolver.current = null;
    setOptions(null);
  };

  const title = options?.title ?? t("deleteTitle");
  return (
    <ConfirmContext.Provider value={confirm}>
      {children}
      <ConfirmDialog
        open={options !== null}
        onOpenChange={(open) => { if (!open) settle(false); }}
        title={title}
        description={options?.description ?? t("irreversible")}
        confirmLabel={options?.confirmLabel ?? (typeof title === "string" && options?.title ? title : t("delete"))}
        danger={options?.danger ?? true}
        onConfirm={() => settle(true)}
      />
    </ConfirmContext.Provider>
  );
}

/**
 * `if (!(await confirm({ title: t("delete", { name }) }))) return;` Without a provider (component
 * tests that render a panel alone) it answers yes, so the action's own behaviour can be tested.
 */
export function useConfirm(): Confirm {
  return useContext(ConfirmContext) ?? (async () => true);
}
