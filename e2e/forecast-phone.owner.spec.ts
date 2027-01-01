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
      const { over, least, room } = await table.evaluate((element) => {
        let box = element.parentElement;
        while (box && getComputedStyle(box).overflowX !== "auto")
          box = box.parentElement;
        if (!box) throw new Error("the table has no scrolling box");
        const before = element.style.width;
        element.style.width = "min-content";
        const least = element.getBoundingClientRect().width;
        element.style.width = before;
        return {
          over: box.scrollWidth - box.clientWidth,
          least: Math.round(least),
          room: box.clientWidth,
        };
      });
      expect
        .soft(over, `${headings[0]}: px past the card at ${width} px`)
        .toBeLessThanOrEqual(0);
      // The iPhone's font drew What to measure next 5% wider than these
      // engines do, and cut its last column on 2027-01-01.
      expect
        .soft(least * 1.06, `${headings[0]}: px it needs, of ${room}`)
        .toBeLessThanOrEqual(room);
    }
  });
}

// On 2027-01-01 the cards between Two at once and The model behind it had no
// bottom line and square corners, with 24 px between them.
test("a card that stands apart has a whole border, and cards that touch share a line", async ({
  page,
}) => {
  test.setTimeout(90_000);
  let apart = 0;
  for (const tab of ["training", "calculators"]) {
    await page.goto(`/fitness?tab=${tab}`);
    const closed = page.locator('[id^="part-"][aria-expanded="false"]:visible');
    await expect(closed.first()).toBeVisible({ timeout: 15_000 });
    await expect(async () => {
      for (let i = (await closed.count()) - 1; i >= 0; i -= 1)
        await closed.nth(i).click({ timeout: 2_000 });
      expect(await closed.count()).toBe(0);
    }).toPass({ timeout: 30_000 });
    await page.waitForLoadState("networkidle");
    const cards = await page.evaluate(() =>
      [...document.querySelectorAll<HTMLElement>(".MuiAccordion-root")]
        // A planned run's row draws one line over itself and is no card.
        .filter((card) => card.offsetParent && card.closest("h3, h4") === null)
        .filter((card) => getComputedStyle(card).borderLeftWidth !== "0px")
        .map((card) => {
          const { bottom } = card.getBoundingClientRect();
          const next = card.nextElementSibling;
          const touches =
            next?.matches(".MuiAccordion-root") === true &&
            Math.abs(next.getBoundingClientRect().top - bottom) < 1;
          const style = getComputedStyle(card);
          return {
            said: (card.textContent ?? "").slice(0, 30),
            touches,
            line: style.borderBottomWidth,
            corner: style.borderBottomLeftRadius,
          };
        }),
    );
    for (const { said, touches, line, corner } of cards) {
      if (!touches) apart += 1;
      expect
        .soft({ line, corner }, `${tab}: ${said}`)
        .toEqual(
          touches
            ? { line: "0px", corner: "0px" }
            : { line: "1px", corner: "8px" },
        );
    }
  }
  expect(apart, "cards that stand apart").toBeGreaterThan(10);
});

test("each line of the Forecast's chips starts at the same edge on a phone", async ({
  page,
}) => {
  await page.setViewportSize({ width: 393, height: 852 });
  await openForecast(page);
  const box = page.getByLabel("Add horizon");
  await expect(box).toBeVisible();
  const starts = await box.evaluate((input) => {
    let group: Element | null = input;
    while (group && !group.querySelector(".MuiChip-root"))
      group = group.parentElement;
    if (!group) throw new Error("the field has no chips");
    const lines = new Map<number, number>();
    const items = [
      ...group.querySelectorAll(".MuiChip-root"),
      ...group.querySelectorAll(".MuiTextField-root"),
    ];
    for (const item of items) {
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
    // The whole field is on the screen, so each tap lands on it.
    await field.evaluate((svg) => svg.scrollIntoView({ block: "center" }));
    const ticks = () => field.locator(":scope > text").allTextContents();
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
      // The box stays on the field, off the axis words, and holds its words.
      const spill = await box.evaluate((group) => {
        const frame = group.querySelector("rect")?.getBoundingClientRect();
        const cells = [
          ...(group.ownerSVGElement?.querySelectorAll(
            ':scope > rect[fill*="%"]:not([data-key])',
          ) ?? []),
        ].map((cell) => cell.getBoundingClientRect());
        if (!frame || cells.length === 0) throw new Error("no box or no field");
        const said = [...group.querySelectorAll("text")].map(
          (text) => text.getBoundingClientRect().right,
        );
        return {
          left: Math.min(...cells.map((c) => c.left)) - frame.left,
          right: frame.right - Math.max(...cells.map((c) => c.right)),
          words: Math.max(...said) + 4 - frame.right,
        };
      });
      for (const [side, px] of Object.entries(spill))
        expect.soft(px, `px the box spills, ${side}`).toBeLessThanOrEqual(1);
      // The ring marks the plan. A dot of the box's own would hide it.
      await expect.soft(box.locator("circle")).toHaveCount(0);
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
