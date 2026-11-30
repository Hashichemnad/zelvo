import AxeBuilder from "@axe-core/playwright";
import type { Page } from "@playwright/test";

/**
 * An axe check of the page from its top (UI redesign task U1). The top bar stays at the top of the
 * window, so after a test has scrolled down, the controls scrolled under it count as covered for
 * axe's target-size rule although a person scrolls them back into view; checking from the top keeps
 * the result about the page, not about where the test left it.
 */
export async function axeFromTop(page: Page): Promise<AxeBuilder> {
  await page.evaluate(() => window.scrollTo(0, 0));
  return new AxeBuilder({ page });
}
