import { expect, type Page } from "@playwright/test";

/** One text field, select, or text area as the page drew it. */
export interface Control {
  /** Where it was found: "as opened", or the tab that was pressed. */
  where: string;
  /** "input[number] Every": the element, its type, and its label. */
  name: string;
  /** The computed font size, in CSS pixels. */
  fontSize: number;
  /** The height of the box around it, in CSS pixels. */
  height: number;
  /** Its left and right edges, in CSS pixels from the page's left edge. */
  left: number;
  right: number;
}

/**
 * Every input, select, and text area a person can type in or pick from,
 * as drawn now. A checkbox, a radio button, a file picker, and the hidden
 * input MUI keeps under its own select take no text, and iOS does not zoom
 * for them.
 */
export function controls(page: Page, where: string): Promise<Control[]> {
  return page.evaluate((where) => {
    const skipped = new Set([
      "checkbox",
      "radio",
      "hidden",
      "file",
      "range",
      "button",
      "submit",
      "reset",
      "color",
      "image",
    ]);
    const found: Control[] = [];
    for (const element of Array.from(
      document.querySelectorAll<HTMLElement>("input, select, textarea"),
    )) {
      const type = element.getAttribute("type") ?? "";
      if (skipped.has(type)) continue;
      if (element.getAttribute("aria-hidden") === "true") continue;
      const box = element.getBoundingClientRect();
      if (box.width === 0 || box.height === 0) continue;
      const style = getComputedStyle(element);
      if (style.visibility === "hidden") continue;
      const id = element.getAttribute("id");
      const label =
        element.getAttribute("aria-label") ??
        (id
          ? document.querySelector(`label[for="${CSS.escape(id)}"]`)
              ?.textContent
          : null) ??
        element.getAttribute("name") ??
        element.getAttribute("placeholder") ??
        "";
      const tag = element.tagName.toLowerCase();
      const frame =
        element.closest<HTMLElement>(".MuiInputBase-root") ?? element;
      found.push({
        where,
        name: `${tag}${type ? `[${type}]` : ""} ${label.trim()}`.trim(),
        fontSize: Number.parseFloat(style.fontSize),
        height: Math.round(frame.getBoundingClientRect().height * 10) / 10,
        left: Math.round(box.left * 10) / 10,
        right: Math.round(box.right * 10) / 10,
      });
    }
    return found;
  }, where);
}

/** The page has drawn: its heading is up and nothing is still loading. */
export async function settle(page: Page) {
  await expect(page.locator("h1").first()).toBeVisible({ timeout: 15_000 });
  await expect(page.locator(".MuiCircularProgress-root")).toHaveCount(0, {
    timeout: 15_000,
  });
}

/**
 * The controls of a page as it opens and under each of its tabs. A tab
 * that leads nowhere new adds nothing.
 */
export async function controlsOfEveryTab(page: Page): Promise<Control[]> {
  const found = await controls(page, "as opened");
  const tabs = page.getByRole("tab");
  const count = await tabs.count();
  for (let index = 0; index < count; index++) {
    const tab = tabs.nth(index);
    if (!(await tab.isVisible()) || !(await tab.isEnabled())) continue;
    const name = ((await tab.textContent()) ?? `${index + 1}`).trim();
    await tab.click();
    await settle(page);
    found.push(...(await controls(page, `tab ${name}`)));
  }
  return found;
}

/** The routes the app serves, from the list the build writes. */
export async function appRoutes(): Promise<string[]> {
  const baseURL = process.env.E2E_BASE_URL ?? "http://localhost:8080";
  const response = await fetch(`${baseURL}/app-routes.json`);
  if (!response.ok) {
    throw new Error(`${baseURL}/app-routes.json answered ${response.status}`);
  }
  return (await response.json()) as string[];
}
