import { expect, type Locator, type Page, test } from "@playwright/test";

// The two tables every calculator on /fitness shares, at phone widths: the
// arithmetic under each answer (MathPanel) and the Pace calculator's own
// table. The race typed here is invented.

const PHONES = [402, 375, 320];
/** A tablet, and a width between it and a phone. */
const BETWEEN = [768, 600];

/** How far the page itself scrolls sideways. */
const pageOverflow = (page: Page) =>
  page.evaluate(
    () =>
      document.documentElement.scrollWidth -
      document.documentElement.clientWidth,
  );

/** Opens an arithmetic panel and returns its table. */
async function openMath(card: Locator, title: string): Promise<Locator> {
  const button = card.getByRole("button", { name: title });
  await button.scrollIntoViewIfNeeded();
  await button.click();
  await expect(button).toHaveAttribute("aria-expanded", "true");
  const table = button
    .locator("xpath=ancestor::*[contains(@class, 'MuiAccordion-root')][1]")
    .getByRole("table");
  await expect(table).toBeVisible();
  return table;
}

/** Every cell of a math table that a reader cannot see whole without a
 *  swipe, with how far it runs past the screen or past its own box. */
function cutCells(table: Locator): Promise<string[]> {
  return table.evaluate((el) => {
    const screen = document.documentElement.clientWidth;
    let box: Element | null = el.parentElement;
    while (box && getComputedStyle(box).overflowX === "visible") {
      box = box.parentElement;
    }
    const edge = Math.min(screen, box?.getBoundingClientRect().right ?? screen);
    return [...el.querySelectorAll("tbody th, tbody td")].flatMap((cell) => {
      const words = document.createRange();
      words.selectNodeContents(cell);
      const past = Math.max(
        words.getBoundingClientRect().right - edge,
        cell.scrollWidth - cell.clientWidth - 1,
      );
      return past > 0.5 ? [`${cell.textContent} (${past.toFixed(0)} px)`] : [];
    });
  });
}

/** Swiped to the far right, the pinned Distance column and the last column
 *  are all that shows. A sliver of the column between them reads as a typo. */
async function expectOnlyLastBesideDistance(table: Locator, width: number) {
  const sliver = await table.evaluate((el) => {
    const scroller = el.parentElement as HTMLElement;
    scroller.scrollLeft = scroller.scrollWidth;
    const cells = [...el.querySelectorAll("thead th")];
    const pin = cells[0].getBoundingClientRect().right;
    const before = cells[cells.length - 2].getBoundingClientRect().right;
    scroller.scrollLeft = 0;
    return before - pin;
  });
  expect(sliver, `px of another column at ${width} px`).toBeLessThan(1);
}

async function expectMathReadsWhole(page: Page, table: Locator) {
  const desktop = page.viewportSize();

  // A desktop keeps the four columns under their headings, on one line each.
  await expect(table.getByRole("columnheader")).toHaveText([
    "Step",
    "With your numbers",
    "Gives",
    "Source",
  ]);
  const first = table.getByRole("row").nth(1).getByRole("cell");
  await expect(first).toHaveCount(4);
  const wide = await Promise.all(
    [0, 1, 2, 3].map((i) => first.nth(i).boundingBox()),
  );
  for (const i of [1, 2, 3]) {
    expect(wide[i]?.x ?? 0).toBeGreaterThan(wide[i - 1]?.x ?? 0);
    expect(Math.abs((wide[i]?.y ?? 0) - (wide[0]?.y ?? 0))).toBeLessThan(1);
  }

  for (const width of [...BETWEEN, ...PHONES]) {
    await page.setViewportSize({ width, height: 812 });
    await expect(table).toBeVisible();
    expect(await cutCells(table), `cells cut at ${width} px`).toEqual([]);
    expect(await pageOverflow(page)).toBeLessThanOrEqual(0);
    // Each step is still a row of four cells to a screen reader.
    await expect(first).toHaveCount(4);
    await expect(table.getByRole("columnheader")).toHaveCount(4);
  }
  if (desktop) await page.setViewportSize(desktop);
}

test("the math under the race paces reads whole on a phone with no swipe", async ({
  page,
}) => {
  await page.goto("/fitness?tab=calculators&open=race-paces");
  const card = page.getByRole("region", { name: "Race paces" });
  await expect(card.getByRole("table", { name: "Race paces" })).toBeVisible({
    timeout: 15_000,
  });
  await expectMathReadsWhole(page, await openMath(card, "Show the math"));
});

test("the math under the pace calculator reads whole on a phone with no swipe", async ({
  page,
}) => {
  await page.goto("/fitness?tab=calculators&open=calculator");
  const card = page.getByRole("region", { name: "Pace calculator" });
  await card.getByLabel("Race distance").fill("5");
  await card.getByLabel("Race time").fill("17:45");
  await card.getByLabel("Rep distance").fill("400");
  await card.getByLabel("Reps", { exact: true }).fill("8");
  await card.getByRole("button", { name: "Calculate" }).click();
  for (const title of [
    "Arithmetic behind the equivalents",
    "Arithmetic behind the reps",
  ]) {
    await expect(card.getByRole("button", { name: title })).toBeVisible({
      timeout: 15_000,
    });
    await expectMathReadsWhole(page, await openMath(card, title));
  }
});

// Seven or eight columns do not fit a phone, so this table scrolls inside
// its own box with Distance pinned. Every cell fits the room beside it.
test("every pace cell reads whole beside Distance on a phone", async ({
  page,
}) => {
  await page.goto("/fitness?tab=calculators&open=calculator");
  const card = page.getByRole("region", { name: "Pace calculator" });
  // A race much faster than the fitness on file fills Gap with long text.
  await card.getByLabel("Race distance").fill("42.195");
  await card.getByLabel("Race time").fill("2:20:00");
  await card.getByRole("button", { name: "Calculate" }).click();
  const table = card.getByRole("table", { name: "Paces" });
  await expect(table).toContainText("faster", { timeout: 15_000 });
  await card.getByLabel("Show pace per mile too").check();
  await expect(table.getByRole("columnheader")).toHaveCount(8);

  for (const width of PHONES) {
    await page.setViewportSize({ width, height: 812 });
    await expect(table).toBeVisible();
    const sizes = await table.evaluate((el) => {
      const rows = [...el.querySelectorAll("tr")];
      const pin = rows[0].children[0].getBoundingClientRect().width;
      const cells = rows.flatMap((row) => [...row.children].slice(1));
      const widest = cells.reduce((a, b) =>
        a.getBoundingClientRect().width >= b.getBoundingClientRect().width
          ? a
          : b,
      );
      return {
        room: (el.parentElement?.clientWidth ?? 0) - pin,
        widest: widest.getBoundingClientRect().width,
        text: widest.textContent,
        // A cell whose words spill past its own box.
        spilled: [...el.querySelectorAll("th, td")]
          .filter((cell) => cell.scrollWidth > cell.clientWidth + 1)
          .map((cell) => cell.textContent),
      };
    });
    expect(
      sizes.widest,
      `"${sizes.text}" beside Distance on a ${width} px screen`,
    ).toBeLessThanOrEqual(sizes.room + 0.5);
    expect(sizes.spilled, `cells that spill at ${width} px`).toEqual([]);
    await expectOnlyLastBesideDistance(table, width);
    // On every current iPhone a heading or a distance stays on one line.
    if (width >= 375) {
      for (const word of ["Split in race", "Half marathon"]) {
        const box = await table.getByText(word, { exact: true }).boundingBox();
        expect(box?.height, word).toBeLessThan(40);
      }
    }
    expect(await pageOverflow(page)).toBeLessThanOrEqual(0);
  }
});

test("the race paces table ends on its last column beside Distance", async ({
  page,
}) => {
  await page.goto("/fitness?tab=calculators&open=race-paces");
  const table = page.getByRole("table", { name: "Race paces" });
  await expect(table).toBeVisible({ timeout: 15_000 });
  for (const width of PHONES) {
    await page.setViewportSize({ width, height: 812 });
    await expectOnlyLastBesideDistance(table, width);
  }
});
