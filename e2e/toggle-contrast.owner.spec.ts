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
//
// A chip that shows only in one state of the data is not on a page with an
// empty database. On 2026-12-31 the filled warning chip measured 3.59:1 in
// the dark scheme, on "Relearning: 0 of 2 days right" at /training and on
// "Muted" at /alerts, and this spec passed. The last tests here put each of
// those two chips on the page and measure it.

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

/** The rows under the floor. */
function under(rows: string[]) {
  return rows.filter(
    (row) => Number(/= ([\d.]+):1$/.exec(row)?.[1]) < AA_NORMAL_TEXT,
  );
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
      expect(under(unique)).toEqual([]);
    });
  }
}

/**
 * A page in a state the server does not hold. The test answers the owner's
 * read with that state and lets no write through, so the database keeps
 * what it had. training.owner.spec.ts and owner-alerts.spec.ts run beside
 * this file and own that state on the server. A visitor's refusal passes
 * through as it is, so the page still signs in.
 */
async function serve(
  page: Page,
  path: string,
  state: (held: Record<string, unknown>) => Record<string, unknown>,
): Promise<string[]> {
  const writes: string[] = [];
  await page.route(`**${path}`, async (route) => {
    const request = route.request();
    if (request.method() !== "GET") {
      writes.push(`${request.method()} ${new URL(request.url()).pathname}`);
      await route.abort();
      return;
    }
    const response = await route.fetch();
    // 404 is the owner's answer for a document never saved.
    if (!response.ok() && response.status() !== 404) {
      await route.fulfill({ response });
      return;
    }
    const held = response.ok() ? await response.json() : {};
    await route.fulfill({ json: state(held) });
  });
  return writes;
}

/** A lesson review missed on 8 Nov 2026 and not yet answered right since. */
const relearningCard = {
  due: "2026-11-09T10:00:00.000Z",
  stability: 1.2,
  difficulty: 7,
  scheduled_days: 1,
  learning_steps: 0,
  reps: 2,
  lapses: 1,
  state: 2,
  last_review: "2026-11-08T10:00:00.000Z",
  relearning: { since: "2026-11-08T10:00:00.000Z", correct: [] },
};

/** A chip a page shows only in one state, and how it gets on the page. */
interface StateChip {
  route: string;
  chip: string;
  /** What shows once the owner's page has drawn. */
  ready: string;
  /** Puts the page in the state. Returns the writes the page tried. */
  arrange: (page: Page) => Promise<string[]>;
  /** The tab that holds the chip, when it is not the one the page opens on. */
  tab?: string;
}

const stateChips: StateChip[] = [
  {
    route: "/training",
    chip: "Relearning: 0 of 2 days right",
    ready: '[aria-label="Overall progress"]',
    arrange: (page: Page) =>
      serve(page, "/api/progress/training", () => ({
        cards: { "lesson:cpp-language": relearningCard },
      })),
    tab: "Review (1)",
  },
  {
    route: "/alerts",
    chip: "Muted",
    ready: 'button:has-text("Test: ring until stopped")',
    arrange: (page: Page) =>
      serve(page, "/api/alerts/status", (held) => ({
        ...held,
        alerts: (held.alerts as Record<string, unknown>[]).map((alert) => ({
          ...alert,
          muted: true,
          skipped: false,
        })),
      })),
  },
];

for (const scheme of ["dark", "light"] as const) {
  for (const { route, chip, ready, arrange, tab } of stateChips) {
    test(`${route} ${scheme}: the "${chip}" chip reaches ${AA_NORMAL_TEXT}:1`, async ({
      page,
      browserName,
    }) => {
      await page.addInitScript((mode) => {
        localStorage.setItem("mui-mode", mode);
      }, scheme);
      const writes = await arrange(page);
      await openAsOwner(page, route, ready);
      await settle(page);
      await expect(page.locator("html")).toHaveAttribute(
        "data-mui-color-scheme",
        scheme,
      );
      if (tab) await page.getByRole("tab", { name: tab }).click();
      await expect(
        page.locator(".MuiChip-root", { hasText: chip }).first(),
      ).toBeVisible({ timeout: 15_000 });

      const rows: string[] = [];
      await measure(page, `${browserName} ${scheme} ${route}`, rows);
      const unique = [...new Set(rows)];
      const measured = unique.filter((row) => row.includes(`"${chip}"`));
      console.log(measured.join("\n"));
      expect(measured.length, `the "${chip}" chip is measured`).toBeGreaterThan(
        0,
      );
      expect(under(unique)).toEqual([]);
      expect(writes, "the test wrote nothing to the server").toEqual([]);
    });
  }
}
