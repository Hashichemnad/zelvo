import { forwardRef, type ButtonHTMLAttributes, type ReactNode } from "react";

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

export interface ButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: ButtonVariant;
  size?: ButtonSize;
  /** Shown before the label; decorative. */
  icon?: ReactNode;
}

/** A button (UI-2): primary, secondary, ghost or danger, in the theme's shape. Type "button" unless said otherwise. */
export const Button = forwardRef<HTMLButtonElement, ButtonProps>(function Button({ variant = "primary", size = "md", icon, className = "", type = "button", children, ...rest }, ref) {
  return (
    <button ref={ref} type={type} className={buttonClass(variant, size, className)} {...rest}>
      {icon}
      {children}
    </button>
  );
});

/** A button with only an icon: its label is read out and shown as a tooltip. */
export const IconButton = forwardRef<HTMLButtonElement, Omit<ButtonProps, "icon"> & { label: string; icon: ReactNode }>(function IconButton(
  { label, icon, variant = "ghost", size = "sm", className = "", type = "button", ...rest }, ref,
) {
  return (
    <button ref={ref} type={type} title={label} className={buttonClass(variant, size, `aspect-square px-1.5 ${className}`)} {...rest}>
      {icon}
      <span className="sr-only">{label}</span>
    </button>
  );
});
