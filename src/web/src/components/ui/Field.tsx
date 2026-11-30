"use client";

import { useId, type InputHTMLAttributes, type ReactNode, type SelectHTMLAttributes, type TextareaHTMLAttributes } from "react";

export const controlClass =
  "w-full rounded-control border border-line bg-surface px-3 py-2 text-ink placeholder:text-ink-muted aria-[invalid=true]:border-bad disabled:opacity-60";

export interface FieldProps {
  label: ReactNode;
  /** Help under the field. */
  hint?: ReactNode;
  /** The problem with the value; the control is then marked invalid and describes it. */
  error?: ReactNode;
  required?: boolean;
  /** Renders the control with the ids it needs. */
  children: (control: { id: string; "aria-describedby"?: string; "aria-invalid"?: boolean; required?: boolean }) => ReactNode;
}

/**
 * A form field (UI-2): a visible label tied to its control, hint and error tied by
 * aria-describedby, required said in words as well as by the control.
 */
export function Field({ label, hint, error, required, children }: FieldProps) {
  const id = useId();
  const described = [hint ? `${id}-hint` : null, error ? `${id}-error` : null].filter(Boolean).join(" ") || undefined;
  return (
    <div className="space-y-1">
      <label htmlFor={id} className="block font-semibold text-ink">
        {label}
        {required && <span className="text-bad" aria-hidden="true"> *</span>}
      </label>
      {children({ id, "aria-describedby": described, "aria-invalid": error ? true : undefined, required })}
      {hint && <p id={`${id}-hint`} className="text-sm text-ink-muted">{hint}</p>}
      {error && <p id={`${id}-error`} className="text-sm font-semibold text-bad">{error}</p>}
    </div>
  );
}

export function Input({ className = "", ...rest }: InputHTMLAttributes<HTMLInputElement>) {
  return <input className={`${controlClass} ${className}`} {...rest} />;
}

export function Select({ className = "", ...rest }: SelectHTMLAttributes<HTMLSelectElement>) {
  return <select className={`${controlClass} ${className}`} {...rest} />;
}

export function Textarea({ className = "", ...rest }: TextareaHTMLAttributes<HTMLTextAreaElement>) {
  return <textarea className={`${controlClass} ${className}`} {...rest} />;
}
