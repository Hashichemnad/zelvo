import { forwardRef, type ButtonHTMLAttributes, type ReactNode } from "react";

import { buttonClass, type ButtonSize, type ButtonVariant } from "./Button.classes";

export { buttonClass, type ButtonSize, type ButtonVariant };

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
