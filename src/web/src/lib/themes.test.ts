import { describe, expect, it } from "vitest";
import { contrast } from "./branding";
import { brandTokens, contrastPairs, isThemeKey, mix, resolveTheme, themeCss, themeKeys, themes } from "./themes";

/** Brand colours tenants may enter: Zelvo's own, saturated and pale ones, near-black and near-white. */
const samples = [
  null, "#0f5c8a", "#7cc4f0", "#ffd400", "#00a86b", "#e60000", "#7a1f3d", "#f2b8c6", "#000000", "#ffffff", "#123456", "#9b59b6",
  "#ff7f00", "#2e7d32", "#00bcd4", "#795548", "#c0ca33", "#e91e63",
];

describe("themes (UI-3)", () => {
  it("has the three themes", () => {
    expect(themeKeys).toEqual(["classic", "enterprise", "modern"]);
    expect(isThemeKey("modern")).toBe(true);
    expect(isThemeKey("neon")).toBe(false);
  });

  for (const key of themeKeys) {
    for (const mode of ["light", "dark"] as const) {
      it(`${key} ${mode} passes WCAG 2.2 AA with every sampled brand colour`, () => {
        for (const brand of samples) {
          for (const pair of contrastPairs(themes[key], mode, brand)) {
            const ratio = contrast(pair.foreground, pair.background);
            expect({ brand, pair: pair.name, ratio, ok: ratio >= pair.minimum }).toEqual({ brand, pair: pair.name, ratio, ok: true });
          }
        }
      });
    }
  }

  it("keeps a brand colour that already passes as it is", () => {
    expect(brandTokens(themes.classic, "light", "#0f5c8a").brand).toBe("#0f5c8a");
    expect(brandTokens(themes.enterprise, "dark", "#7cc4f0").brand).toBe("#7cc4f0");
  });

  it("darkens or lightens a brand colour that would fail to the nearest passing shade", () => {
    const yellow = brandTokens(themes.modern, "light", "#ffd400").brand;
    expect(yellow).not.toBe("#ffd400");
    expect(contrast(yellow, themes.modern.light.canvas)).toBeGreaterThanOrEqual(4.5);
    const navy = brandTokens(themes.classic, "dark", "#123456").brand;
    expect(contrast(navy, themes.classic.dark.surface)).toBeGreaterThanOrEqual(4.5);
  });

  it("writes only theme values and checked colours into the style sheet", () => {
    const css = themeCss({ theme: "enterprise", mode: null, lightColour: "#7a1f3d", darkColour: "red;}body{x:1" });
    expect(css).toContain("--color-brand:#7a1f3d");
    expect(css).toContain("@media (prefers-color-scheme: dark)");
    expect(css).not.toContain("red;}");
    expect(css).toContain("font-size:93.75%");
    expect(themeCss({ theme: "modern", mode: "dark", lightColour: null, darkColour: null })).not.toContain("@media");
    // Unknown theme keys are Zelvo Classic.
    expect(themeCss({ theme: "x" as never, mode: "light", lightColour: null, darkColour: null })).toContain("--radius-card:0.75rem");
  });

  it("resolves the person's choice, then the tenant's theme and the device", () => {
    expect(resolveTheme({ theme: "modern", colourScheme: "Dark" }, "enterprise", "light")).toEqual({ theme: "modern", mode: "dark" });
    expect(resolveTheme({ theme: null, colourScheme: null }, "enterprise", "light")).toEqual({ theme: "enterprise", mode: "light" });
    expect(resolveTheme(null, "bogus", null)).toEqual({ theme: "classic", mode: null });
  });

  it("mixes colours", () => {
    expect(mix("#000000", "#ffffff", 0.5)).toBe("#808080");
  });
});
