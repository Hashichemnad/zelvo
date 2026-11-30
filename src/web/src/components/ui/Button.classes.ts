/** Class helpers of buttons and controls, usable in server and client files. */
export type ButtonVariant = "primary" | "secondary" | "ghost" | "danger";
export type ButtonSize = "sm" | "md";

const variants: Record<ButtonVariant, string> = {
  primary: "bg-brand text-on-brand hover:brightness-110 border border-transparent",
  secondary: "border border-line bg-surface text-ink hover:bg-surface-muted",
  ghost: "border border-transparent text-ink hover:bg-surface-muted",
  danger: "border border-bad bg-surface text-bad hover:bg-surface-muted",
};

const sizes: Record<ButtonSize, string> = {
  sm: "px-2.5 py-1 text-sm",
  md: "px-4 py-2",
};

/** The classes of a button, also for links that look like one. */
export function buttonClass(variant: ButtonVariant = "primary", size: ButtonSize = "md", extra = ""): string {
  return `inline-flex items-center justify-center gap-2 rounded-control font-semibold transition duration-(--motion-duration) disabled:cursor-not-allowed disabled:opacity-60 ${variants[variant]} ${sizes[size]} ${extra}`.trim();
}


export const controlClass =
  "w-full rounded-control border border-line bg-surface px-3 py-2 text-ink placeholder:text-ink-muted aria-[invalid=true]:border-bad disabled:opacity-60";
