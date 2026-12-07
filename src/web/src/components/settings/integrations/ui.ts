import { buttonClass as designButton, controlClass } from "@/components/ui/Button.classes";

/**
 * Shared classes of the Settings screens (logical properties only, for both directions). Task U4:
 * they come from the component library, so every Settings list and form follows the theme
 * (shapes, density, the brand's button text) the same way the components do.
 */
export const buttonClass = "inline-flex items-center justify-center gap-2 rounded-control px-4 py-2 font-semibold disabled:cursor-not-allowed disabled:opacity-60";
export const primaryButton = designButton("primary");
export const secondaryButton = designButton("secondary");
export const dangerButton = designButton("danger");
export const inputClass = `block ${controlClass}`;
/** Lists: the theme's row density and muted, sticky column headers (as the DataTable). */
export const tableClass =
  "w-full border-collapse text-start text-sm [&_thead_th]:bg-surface-muted [&_thead_th]:font-semibold [&_thead_th]:text-ink-muted [&_tbody_tr:hover]:bg-surface-muted [&_td>a]:inline-block [&_td>a]:min-h-[24px]";
export const cellClass = "border-b border-line px-3 py-(--space-row) text-start align-top";
/** Technical text (URLs, keys, JSON) is shown left to right in both languages. */
export const codeClass = "block max-w-full overflow-x-auto whitespace-pre-wrap break-all rounded bg-surface-muted px-2 py-1 text-sm";
