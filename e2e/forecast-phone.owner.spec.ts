import { expect, type Page, test } from "@playwright/test";

// The Forecast tables on a phone. On 2027-01-01 the Elasticity column of
// Where the time goes was cut by the card's edge on a 402 px iPhone.
const TABLES = [
  ["Zone", "Next hour buys"],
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
    // WebKit took 32 s here on 2027-01-01 with other jobs on the machine,
    // against 12 s alone. The default limit is 30 s.
    test.setTimeout(90_000);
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

test("each line of the Forecast's chips starts at the same edge on a phone", async ({
  page,
}) => {
  await page.setViewportSize({ width: 393, height: 852 });
  await openForecast(page);
  const box = page.getByLabel("Add horizon");
  await expect(box).toBeVisible();
  const starts = await box.evaluate((input) => {
    let row: Element | null = input;
    while (row && getComputedStyle(row).flexWrap !== "wrap")
      row = row.parentElement;
    if (!row) throw new Error("the chips have no wrapping row");
    const lines = new Map<number, number>();
    for (const item of row.children) {
      const { top, left } = item.getBoundingClientRect();
      const line = Math.round(top);
      lines.set(line, Math.min(lines.get(line) ?? left, left));
    }
    return [...lines.values()].map(Math.round);
  });
  expect(starts.length, "lines of chips").toBeGreaterThan(1);
  expect([...new Set(starts)], "where each line starts").toHaveLength(1);
});

test.describe("on a touch screen", () => {
  test.use({ hasTouch: true, viewport: { width: 393, height: 660 } });

  // On 2027-01-01 a tap set 10.4 hours a week. The field was drawn again with
  // its axes around the new plan, the box stayed on its old cell, and it read
  // 14.9 hours. The page also moved 52 px under the finger, because the
  // change of plan added a button to a card above the field.
  test("a tap on Two at once sets the plan, the box reads that plan, and the field holds still", async ({
    page,
  }) => {
    test.setTimeout(90_000);
    await openForecast(page);
    const row = page.getByRole("button", { name: "Two at once" });
    if ((await row.getAttribute("aria-expanded")) === "false")
      await row.click();
    const field = page.locator('svg[aria-label^="Predicted race time over"]');
    await field.scrollIntoViewIfNeeded();
    const ticks = () =>
      field.locator('text[text-anchor="middle"]').allTextContents();
    const top = async () => (await field.boundingBox())?.y ?? Number.NaN;
    // The sections above finish opening before the field's place is read.
    let before = Number.NaN;
    await expect(async () => {
      const last = before;
      before = await top();
      expect(before).toBe(last);
    }).toPass({ intervals: [500] });

    for (const [across, down] of [
      [0.75, 0.4],
      [0.3, 0.6],
    ]) {
      const axes = await ticks();
      const from = await top();
      const place = await field.boundingBox();
      if (!place) throw new Error("the field has no place");
      await page.touchscreen.tap(
        place.x + place.width * across,
        place.y + place.height * down,
      );
      const box = field.getByTestId("hover-readout");
      await expect(box).toBeVisible();
      // The press opens the box and the click that follows sets the plan.
      await page.waitForTimeout(200);
      const set = (await box.locator("text").allTextContents()).slice(1);
      await expect.poll(ticks, { timeout: 15_000 }).not.toEqual(axes);

      expect
        .soft((await box.locator("text").allTextContents()).slice(1))
        .toEqual(set);
      const ring = field.locator('circle[r="5"]');
      const dot = box.locator("circle");
      for (const axis of ["cx", "cy"]) {
        expect
          .soft(Number(await dot.getAttribute(axis)), `the dot's ${axis}`)
          .toBeCloseTo(Number(await ring.getAttribute(axis)), 1);
      }
      // The answer above the field lands after the field does.
      await page.waitForTimeout(1_500);
      expect
        .soft(Math.abs((await top()) - from), "px the field moved")
        .toBeLessThanOrEqual(1);
    }
  });

  test("the sentence over Two at once names no mouse", async ({ page }) => {
    await openForecast(page);
    await page.getByRole("button", { name: "Two at once" }).click();
    await expect(page.getByText(/is faster\./)).toHaveText(
      /Pick a point on the field to move both factors there\.$/,
    );
  });
});
