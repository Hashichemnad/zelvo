/**
 * Themes of the web app (UI-3, UI redesign task U1): Zelvo Classic, Enterprise and Modern, each in
 * light and dark mode. Themes differ only in design tokens (CSS variables): colours, type size,
 * spacing, radius, shadow and motion. Components never name a theme; they use the tokens through
 * Tailwind (`bg-surface`, `rounded-card`, `shadow-card`, `p-(--space-card)` …).
 *
 * The tenant's brand colour (F1) is used in every theme. Where it would not reach WCAG 2.2 AA
 * contrast on a theme's surfaces, the nearest darker (light mode) or lighter (dark mode) shade that
 * does is used instead, so every theme passes with every brand colour (decision 4 of the UI
 * redesign plan; checked by themes.test.ts).
 */

import { contrast, isColour, minimumContrast } from "./branding";

export const themeKeys = ["classic", "enterprise", "modern"] as const;
export type ThemeKey = (typeof themeKeys)[number];
export type ColourScheme = "Light" | "Dark";
export type Mode = "light" | "dark";

export function isThemeKey(value: unknown): value is ThemeKey {
  return typeof value === "string" && (themeKeys as readonly string[]).includes(value);
}

/** Colours of one mode of a theme (all #rrggbb). */
export interface Palette {
  /** The page behind cards. */
  canvas: string;
  /** Cards, panels, the top bar. */
  surface: string;
  /** Muted areas: table headers, inputs' background, hovered rows. */
  surfaceMuted: string;
  line: string;
  ink: string;
  inkMuted: string;
  ok: string;
  warn: string;
  bad: string;
  /** The theme's own accent, used while the tenant has not published a brand colour. */
  brand: string;
  /** Side navigation. */
  nav: string;
  navInk: string;
  navInkMuted: string;
}

export interface Theme {
  key: ThemeKey;
  light: Palette;
  dark: Palette;
  /** Whether the side navigation uses the brand's soft tint for the current page (else a stronger bar). */
  navStyle: "tint" | "bar" | "pill";
  /** Root font size as a percentage (16 px = 100 %), so the whole layout follows the theme's density. */
  rootSize: string;
  radius: { card: string; control: string; pill: string };
  shadow: { card: string; raised: string };
  space: { page: string; card: string; gap: string; row: string };
  motion: string;
}

const classicLight: Palette = {
  canvas: "#f7f9fb", surface: "#ffffff", surfaceMuted: "#f1f4f7", line: "#d5dce3", ink: "#1a1f24", inkMuted: "#4a5560",
  ok: "#1b7a43", warn: "#8f5400", bad: "#b42318", brand: "#0f5c8a", nav: "#ffffff", navInk: "#1a1f24", navInkMuted: "#4a5560",
};
const classicDark: Palette = {
  canvas: "#0e1216", surface: "#141a20", surfaceMuted: "#1f2830", line: "#2f3a45", ink: "#e8edf2", inkMuted: "#aab6c2",
  ok: "#4cc47f", warn: "#f0a63a", bad: "#ff7b6e", brand: "#7cc4f0", nav: "#141a20", navInk: "#e8edf2", navInkMuted: "#aab6c2",
};

export const themes: Record<ThemeKey, Theme> = {
  classic: {
    key: "classic",
    light: classicLight,
    dark: classicDark,
    navStyle: "tint",
    rootSize: "100%",
    radius: { card: "0.75rem", control: "0.375rem", pill: "9999px" },
    shadow: { card: "none", raised: "0 8px 24px rgb(15 30 45 / 0.16)" },
    space: { page: "1.5rem", card: "1.25rem", gap: "1.5rem", row: "0.625rem" },
    motion: "120ms",
  },
  enterprise: {
    key: "enterprise",
    light: {
      canvas: "#eef0f3", surface: "#ffffff", surfaceMuted: "#f5f6f8", line: "#d3d8df", ink: "#15191e", inkMuted: "#4a535e",
      ok: "#176b35", warn: "#8a5100", bad: "#b3261e", brand: "#0b5cad", nav: "#1c2633", navInk: "#f1f4f8", navInkMuted: "#b8c2cf",
    },
    dark: {
      canvas: "#0d1014", surface: "#171b21", surfaceMuted: "#1e232b", line: "#313843", ink: "#e5e8ec", inkMuted: "#a9b2bd",
      ok: "#56c47f", warn: "#eaa64a", bad: "#ff8a80", brand: "#78b6ff", nav: "#11151b", navInk: "#e5e8ec", navInkMuted: "#a9b2bd",
    },
    navStyle: "bar",
    rootSize: "93.75%",
    radius: { card: "0.25rem", control: "0.25rem", pill: "0.25rem" },
    shadow: { card: "0 1px 2px rgb(16 24 40 / 0.06)", raised: "0 6px 16px rgb(16 24 40 / 0.18)" },
    space: { page: "1rem", card: "1rem", gap: "1rem", row: "0.375rem" },
    motion: "80ms",
  },
  modern: {
    key: "modern",
    light: {
      canvas: "#f4f5fa", surface: "#ffffff", surfaceMuted: "#eff1f7", line: "#e0e3ec", ink: "#131722", inkMuted: "#4f566a",
      ok: "#16794a", warn: "#8c5300", bad: "#b8232f", brand: "#4338ca", nav: "#f4f5fa", navInk: "#131722", navInkMuted: "#4f566a",
    },
    dark: {
      canvas: "#0b0d14", surface: "#151826", surfaceMuted: "#1d2133", line: "#2b3047", ink: "#eceef6", inkMuted: "#a9afc4",
      ok: "#5fd39a", warn: "#f2b25c", bad: "#ff8d94", brand: "#a9b4ff", nav: "#0b0d14", navInk: "#eceef6", navInkMuted: "#a9afc4",
    },
    navStyle: "pill",
    rootSize: "100%",
    radius: { card: "1.125rem", control: "0.625rem", pill: "9999px" },
    shadow: { card: "0 1px 2px rgb(20 24 40 / 0.05), 0 8px 24px rgb(20 24 40 / 0.06)", raised: "0 18px 48px rgb(20 24 40 / 0.22)" },
    space: { page: "2rem", card: "1.75rem", gap: "2rem", row: "0.875rem" },
    motion: "200ms",
  },
};

// --- Colour arithmetic ---------------------------------------------------------------------------

function rgb(colour: string): [number, number, number] {
  return [1, 3, 5].map((i) => parseInt(colour.slice(i, i + 2), 16)) as [number, number, number];
}

function hex([r, g, b]: [number, number, number]): string {
  return `#${[r, g, b].map((v) => Math.round(Math.min(255, Math.max(0, v))).toString(16).padStart(2, "0")).join("")}`;
}

/** `amount` of `a` mixed into `b` (sRGB), as #rrggbb. */
export function mix(a: string, b: string, amount: number): string {
  const x = rgb(a);
  const y = rgb(b);
  return hex([x[0] * amount + y[0] * (1 - amount), x[1] * amount + y[1] * (1 - amount), x[2] * amount + y[2] * (1 - amount)]);
}

/** Unrounded contrast, so a shade never passes only by rounding. */
function ratio(a: string, b: string): number {
  return contrast(a, b) - 0.005;
}

/**
 * The colour itself when it reaches `minimumContrast` against every background and against the
 * text placed on it, else the nearest shade towards black (light mode) or white (dark mode) that does.
 */
function fit(colour: string, backgrounds: string[], onColour: string, towards: string): string {
  for (let step = 0; step <= 50; step++) {
    const shade = step === 0 ? colour : mix(towards, colour, step / 50);
    if (backgrounds.every((b) => ratio(shade, b) >= minimumContrast) && ratio(onColour, shade) >= minimumContrast) {
      return shade;
    }
  }
  return towards === "#000000" ? "#000000" : "#ffffff";
}

/** Brand tokens of one mode of a theme. */
export interface BrandTokens {
  /** Links, focus rings, primary buttons' background, the current page in the navigation. */
  brand: string;
  /** Text and icons on `brand` (primary buttons). */
  onBrand: string;
  /** A soft tint of the brand for selected rows and the current navigation entry. */
  brandSoft: string;
  /** The current navigation entry's text. */
  navCurrentInk: string;
  /** The current navigation entry's background. */
  navCurrent: string;
}

export function brandTokens(theme: Theme, mode: Mode, brandColour: string | null): BrandTokens {
  const palette = theme[mode];
  const start = isColour(brandColour) ? brandColour : palette.brand;
  // Existing buttons write `bg-brand text-surface`, so the text on the brand is the surface colour.
  const onBrand = palette.surface;
  const towards = mode === "light" ? "#000000" : "#ffffff";
  const textBackgrounds = [palette.surface, palette.canvas, palette.surfaceMuted];
  const tint = mode === "light" ? 0.1 : 0.16;
  let brand = fit(start, textBackgrounds, onBrand, towards);
  let brandSoft = mix(brand, palette.surface, tint);
  // The brand also stands as text on its own soft tint (selected rows); the tint follows the brand,
  // so both are fitted again until they agree.
  for (let round = 0; round < 10 && ratio(brand, brandSoft) < minimumContrast; round++) {
    brand = fit(mix(towards, brand, 0.04), [...textBackgrounds, brandSoft], onBrand, towards);
    brandSoft = mix(brand, palette.surface, tint);
  }
  let navCurrent: string;
  let navCurrentInk: string;
  if (theme.navStyle === "bar") {
    // A dark navigation in both modes: a lighter band and the navigation's own light text.
    navCurrent = mix("#ffffff", palette.nav, 0.12);
    navCurrentInk = palette.navInk;
  } else if (theme.navStyle === "pill") {
    navCurrent = palette.surface;
    navCurrentInk = fit(brand, [palette.surface, palette.nav], onBrand, towards);
  } else {
    navCurrent = brandSoft;
    navCurrentInk = brand;
  }
  return { brand, onBrand, brandSoft, navCurrent, navCurrentInk };
}

/** The colour of the current entry's marker bar in the dark navigation of Enterprise (3:1 against the navigation). */
function navMarker(theme: Theme, mode: Mode, brandColour: string | null): string {
  if (theme.navStyle !== "bar") return "transparent";
  const darkBrand = brandTokens(theme, "dark", mode === "dark" ? brandColour : null).brand;
  return contrast(darkBrand, theme[mode].nav) >= 3 ? darkBrand : theme[mode].navInk;
}

function modeVariables(theme: Theme, mode: Mode, brandColour: string | null): string {
  const p = theme[mode];
  const b = brandTokens(theme, mode, brandColour);
  const vars: Record<string, string> = {
    "--color-canvas": p.canvas,
    "--color-surface": p.surface,
    "--color-surface-muted": p.surfaceMuted,
    "--color-line": p.line,
    "--color-ink": p.ink,
    "--color-ink-muted": p.inkMuted,
    "--color-ok": p.ok,
    "--color-warn": p.warn,
    "--color-bad": p.bad,
    "--color-brand": b.brand,
    "--color-on-brand": b.onBrand,
    "--color-brand-soft": b.brandSoft,
    "--color-nav": p.nav,
    "--color-nav-ink": p.navInk,
    "--color-nav-ink-muted": p.navInkMuted,
    "--color-nav-current": b.navCurrent,
    "--color-nav-current-ink": b.navCurrentInk,
    "--color-nav-marker": navMarker(theme, mode, brandColour),
    "--color-nav-hover": mix(p.navInk, p.nav, 0.08),
  };
  return Object.entries(vars).map(([k, v]) => `${k}:${v};`).join("") + `color-scheme:${mode};`;
}

/** Variables every mode of a theme shares: type size, radius, shadow, spacing, motion. */
function shapeVariables(theme: Theme): string {
  const vars: Record<string, string> = {
    "--radius-card": theme.radius.card,
    "--radius-control": theme.radius.control,
    "--radius-pill": theme.radius.pill,
    "--shadow-card": theme.shadow.card,
    "--shadow-raised": theme.shadow.raised,
    "--space-page": theme.space.page,
    "--space-card": theme.space.card,
    "--space-gap": theme.space.gap,
    "--space-row": theme.space.row,
    "--motion-duration": theme.motion,
  };
  return Object.entries(vars).map(([k, v]) => `${k}:${v};`).join("") + `font-size:${theme.rootSize};`;
}

export interface ThemeChoice {
  theme: ThemeKey;
  /** Light or dark, or null to follow the device (prefers-color-scheme). */
  mode: Mode | null;
  /** The tenant's published brand colours (F1), or null for the theme's own accent. */
  lightColour: string | null;
  darkColour: string | null;
}

/**
 * The style sheet of a theme choice for `<html>`. Only values from the theme tables and colours that
 * passed the `#rrggbb` check reach it, so nothing else can be written into the page's CSS.
 */
export function themeCss({ theme: key, mode, lightColour, darkColour }: ThemeChoice): string {
  const theme = themes[isThemeKey(key) ? key : "classic"];
  const light = isColour(lightColour) ? lightColour : null;
  const dark = isColour(darkColour) ? darkColour : null;
  const shape = `:root{${shapeVariables(theme)}}`;
  const lightVars = modeVariables(theme, "light", light);
  const darkVars = modeVariables(theme, "dark", dark);
  if (mode === "light") return `${shape}:root{${lightVars}}`;
  if (mode === "dark") return `${shape}:root{${darkVars}}`;
  return `${shape}:root{${lightVars}}@media (prefers-color-scheme: dark){:root{${darkVars}}}`;
}

/** Text and background pairs that must reach AA in a theme's mode (for the tests and the branding preview). */
export function contrastPairs(theme: Theme, mode: Mode, brandColour: string | null): { name: string; foreground: string; background: string; minimum: number }[] {
  const p = theme[mode];
  const b = brandTokens(theme, mode, brandColour);
  const text = (name: string, foreground: string, background: string) => ({ name, foreground, background, minimum: minimumContrast });
  const pairs = [
    ...(["surface", "canvas", "surfaceMuted"] as const).flatMap((bg) => [
      text(`ink/${bg}`, p.ink, p[bg]),
      text(`inkMuted/${bg}`, p.inkMuted, p[bg]),
      text(`brand/${bg}`, b.brand, p[bg]),
      text(`ok/${bg}`, p.ok, p[bg]),
      text(`warn/${bg}`, p.warn, p[bg]),
      text(`bad/${bg}`, p.bad, p[bg]),
    ]),
    text("brand/brandSoft", b.brand, b.brandSoft),
    text("ink/brandSoft", p.ink, b.brandSoft),
    text("onBrand/brand", b.onBrand, b.brand),
    text("navInk/nav", p.navInk, p.nav),
    text("navInkMuted/nav", p.navInkMuted, p.nav),
    text("navCurrentInk/navCurrent", b.navCurrentInk, b.navCurrent),
    { name: "line/surface (non-text)", foreground: p.line, background: p.surface, minimum: 1.2 },
  ];
  if (theme.navStyle === "bar") {
    pairs.push({ name: "navMarker/nav (non-text)", foreground: navMarker(theme, mode, brandColour), background: p.nav, minimum: 3 });
  }
  return pairs;
}

/** The theme and mode that apply: the person's own choices, then the tenant's theme and the device's mode. */
export function resolveTheme(own: { theme?: string | null; colourScheme?: ColourScheme | null } | null | undefined, tenantTheme: string | null | undefined, deviceMode?: string | null): { theme: ThemeKey; mode: Mode | null } {
  const theme = isThemeKey(own?.theme) ? own.theme : isThemeKey(tenantTheme) ? tenantTheme : "classic";
  const fromProfile = own?.colourScheme === "Dark" ? "dark" : own?.colourScheme === "Light" ? "light" : null;
  const fromDevice = deviceMode === "dark" || deviceMode === "light" ? deviceMode : null;
  return { theme, mode: fromProfile ?? fromDevice };
}

/** Cookie that keeps a visitor's (or a person's, on this device) light or dark choice. */
export const modeCookie = "zelvo-mode";
