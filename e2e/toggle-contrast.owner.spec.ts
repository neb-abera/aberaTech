import { expect, type Page, test } from "@playwright/test";
import { buttonContrast } from "./contrast";
import { settle } from "./form-controls";
import { openAsOwner } from "./owner-session";

// A toggle button, a tab, and a chip each show a picked and an unpicked
// state, and the text of both has to reach 4.5:1 in both schemes. On
// 2026-11-25 the Repeat toggle on /alerts measured 4.26:1 picked in the
// dark scheme and 4.45:1 unpicked in the light one, with the theme's own
// toggle colors. This spec holds every such control on the pages that have
// one, as painted, in all three engines. A toggle group and a tab list
// each show one picked item beside the unpicked ones, so both states are
// on the page without a press.

const AA_NORMAL_TEXT = 4.5;

const SELECTED_STATE = '.MuiToggleButton-root, [role="tab"], .MuiChip-root';

/** The pages with a toggle button or tabs, and what shows once each has drawn. */
const pages = ["/alerts", "/dates", "/fitness", "/training"];

async function measure(page: Page, label: string, rows: string[]) {
  await page.mouse.move(0, 0);
  await page.evaluate(() =>
    Promise.all(
      document.getAnimations().map((a) => a.finished.catch(() => undefined)),
    ),
  );
  for (const m of await buttonContrast(page, SELECTED_STATE)) {
    rows.push(
      `${label}: "${m.text}" ${m.selected ? "picked" : "unpicked"}${m.disabled ? " (disabled)" : ""} ${m.color} on ${m.background} = ${m.ratio}:1`,
    );
  }
}

for (const scheme of ["dark", "light"] as const) {
  for (const route of pages) {
    test(`${route} ${scheme}: every toggle, tab, and chip reaches ${AA_NORMAL_TEXT}:1 picked and unpicked`, async ({
      page,
      browserName,
    }) => {
      await page.addInitScript((mode) => {
        localStorage.setItem("mui-mode", mode);
      }, scheme);
      await openAsOwner(
        page,
        "/alerts",
        'button:has-text("Test: ring until stopped")',
      );
      await page.goto(route);
      await settle(page);
      await expect(page.locator("html")).toHaveAttribute(
        "data-mui-color-scheme",
        scheme,
      );

      const rows: string[] = [];
      const label = `${browserName} ${scheme} ${route}`;
      await measure(page, label, rows);
      // Each tab in turn, so each is measured picked and its panel's
      // toggles are on the page.
      const tabs = page.getByRole("tab");
      const count = await tabs.count();
      for (let index = 0; index < count; index++) {
        const tab = tabs.nth(index);
        if (!(await tab.isVisible()) || !(await tab.isEnabled())) continue;
        const name = ((await tab.textContent()) ?? `${index + 1}`).trim();
        await tab.click();
        await settle(page);
        await measure(page, `${label} tab ${name}`, rows);
      }
      const unique = [...new Set(rows)];
      console.log(unique.join("\n"));
      expect(
        unique.length,
        "a toggle, a tab, or a chip is on the page",
      ).toBeGreaterThan(0);
      expect(
        unique.filter(
          (row) => Number(/= ([\d.]+):1$/.exec(row)?.[1]) < AA_NORMAL_TEXT,
        ),
      ).toEqual([]);
    });
  }
}
