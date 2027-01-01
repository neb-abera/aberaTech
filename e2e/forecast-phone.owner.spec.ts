import { expect, type Page, test } from "@playwright/test";

// The Forecast tables on a phone. On 2027-01-01 the Elasticity column of
// Where the time goes was cut by the card's edge on a 402 px iPhone.
const TABLES = [
  ["Horizon", "VDOT (80% range)"],
  ["Factor", "Elasticity"],
  ["Measurement", "Interval now"],
  ["Parameter", "Median"],
] as const;

async function openForecast(page: Page) {
  await page.goto("/fitness?tab=calculators&open=projection");
  await expect(page.getByText("Projected fitness")).toBeVisible({
    timeout: 30_000,
  });
  for (const name of [
    "Where the time goes",
    "What to measure next",
    "The model behind it",
  ]) {
    const section = page.getByRole("button", { name });
    await expect(section).toHaveAttribute("aria-expanded", "false", {
      timeout: 30_000,
    });
    await section.click();
  }
}

for (const width of [393, 1280]) {
  test(`each Forecast number table fits its card, ${width} px wide`, async ({
    page,
  }) => {
    await page.setViewportSize({ width, height: 852 });
    await openForecast(page);
    for (const headings of TABLES) {
      let table = page.locator("table");
      for (const heading of headings)
        table = table.filter({
          has: page.getByRole("columnheader", { name: heading, exact: true }),
        });
      await expect(table).toBeVisible({ timeout: 15_000 });
      const over = await table.evaluate((element) => {
        let box = element.parentElement;
        while (box && getComputedStyle(box).overflowX !== "auto")
          box = box.parentElement;
        if (!box) throw new Error("the table has no scrolling box");
        return box.scrollWidth - box.clientWidth;
      });
      expect
        .soft(over, `${headings[0]}: px past the card at ${width} px`)
        .toBeLessThanOrEqual(0);
    }
  });
}
