import { expect, type Page, test } from "@playwright/test";

// The Race paces section of /fitness, Calculators tab: what to hold in a
// race at each distance. Its max heart rate is logged on the Thresholds card
// of the Data tab. Every value typed here is invented, and the entry logged
// is removed before the test ends.

// One test logs a max heart rate that the other reads, so they run in order.
test.describe.configure({ mode: "default" });

const DISTANCES = [
  "1,500 m",
  "1 mile",
  "3,200 m",
  "2 mile",
  "5 km",
  "5 mile",
  "10 km",
  "10 mile",
  "Half marathon",
  "Marathon ‡",
];

const HEADINGS = [
  "Distance",
  "Time",
  "Per km",
  /^km\/h at \d+(\.\d+)?%$/,
  "Heart rate, bpm",
  "% of VO2max",
  "Nearest training pace",
];

/** The day this many days from today, as the browser's day reads. */
function dayFromToday(days: number): string {
  const day = new Date();
  day.setDate(day.getDate() + days);
  return day.toLocaleDateString("en-CA");
}

/** Removes every logged max heart rate, so a run starts from none whatever
 *  an earlier run left in the database. */
async function clearMaxHeartRate(page: Page) {
  const held = await page.request.get("/api/fitness/thresholds");
  expect(held.ok()).toBe(true);
  for (const entry of (await held.json()) as { id: string; kind: string }[]) {
    if (entry.kind !== "max-hr") continue;
    const gone = await page.request.delete(
      `/api/fitness/thresholds/${entry.id}`,
    );
    expect(gone.ok()).toBe(true);
  }
}

async function openRacePaces(page: Page) {
  await page.goto("/fitness?tab=calculators");
  const header = page.getByRole("button", { name: "Race paces" });
  await expect(header).toHaveAttribute("aria-expanded", "false", {
    timeout: 15_000,
  });
  await header.click();
  const table = page.getByRole("table", { name: "Race paces" });
  await expect(table).toBeVisible({ timeout: 15_000 });
  return table;
}

test("Race paces sits closed after the training paces and opens on one tap", async ({
  page,
}) => {
  await clearMaxHeartRate(page);
  await page.goto("/fitness?tab=calculators");
  const sections = page.locator('[id^="part-"][aria-expanded]:visible');
  await expect(sections).toHaveText(
    [
      "Run time forecast",
      "Pace calculator",
      "Today's training paces (Daniels)",
      "Race paces",
      "Pace scale",
      "Good times",
    ],
    { timeout: 15_000 },
  );

  const table = await openRacePaces(page);
  await expect(table.getByRole("columnheader")).toHaveText(HEADINGS);
  await expect(table.locator("tbody tr > :first-child")).toHaveText(DISTANCES);

  // Each race has a time, a pace, a belt speed, and a share of VO2max.
  const fiveK = table.locator("tbody tr").nth(4).locator("th, td");
  await expect(fiveK.nth(1)).toHaveText(/^\d\d:\d\d$/);
  await expect(fiveK.nth(2)).toHaveText(/^\d:\d\d$/);
  await expect(fiveK.nth(3)).toHaveText(/^\d{1,2}\.\d$/);
  await expect(fiveK.nth(5)).toHaveText(/^\d{2,3}%$/);
  await expect(fiveK.nth(6)).toHaveText(/^(E|Mod|M|T|LT|I|R) \S/);
  // The marathon is the slowest race, so it sits in or beside the M band.
  await expect(
    table.locator("tbody tr").nth(9).locator("th, td").nth(6),
  ).toHaveText(/^M inside \d:\d\d to \d:\d\d/);

  // With no max heart rate logged, nothing is estimated, and the card says
  // where to log one.
  const card = page.getByRole("region", { name: "Race paces" });
  await expect(card).toContainText("What to hold in a race at each distance");
  await expect(card).toContainText(/treadmill speed at \d+(\.\d+)?% incline/);
  await expect(card).toContainText("No max heart rate is logged");
  await expect(card).not.toContainText("est.");
  await expect(card).toContainText("‡ The marathon row assumes marathon");
  await expect(card.getByRole("link", { name: "Thresholds" })).toHaveAttribute(
    "href",
    "/fitness?tab=data&open=thresholds",
  );

  // Every heading says what it means on a tap, and a tap elsewhere closes it.
  const tip = page.getByRole("tooltip");
  for (const info of await table
    .getByRole("button", { name: /^What .+ means$/ })
    .all()) {
    await info.click();
    await expect(tip).toHaveText(/.{20,}/);
    await card.getByText("What to hold in a race").click();
    await expect(tip).toHaveCount(0);
  }
  await expect(
    table.getByRole("button", { name: /^What .+ means$/ }),
  ).toHaveCount(7);
  await table
    .getByRole("button", { name: "What Heart rate, bpm means" })
    .click();
  await expect(tip).toContainText("Esteve-Lanao");
  await card.getByText("What to hold in a race").click();
  // The tip fades for 200 ms where it was placed. It is gone before the page
  // is measured, or its old place counts as width.
  await expect(tip).toHaveCount(0);

  // The arithmetic and the sources are one tap away.
  await card.getByRole("button", { name: "Show the math" }).click();
  await expect(card).toContainText("93.819");
  await expect(
    card.getByRole("link", { name: /Esteve-Lanao|PLoS ONE/ }).first(),
  ).toHaveAttribute("href", "https://doi.org/10.1371/journal.pone.0002943");

  // On a desktop the seven columns fit with no sideways scroll.
  const scroller = table.locator("xpath=..");
  expect(
    await scroller.evaluate((el) => el.scrollWidth - el.clientWidth),
  ).toBeLessThanOrEqual(1);

  // On a phone the page stays still, the table scrolls inside its own box,
  // and the distance stays in view.
  await page.setViewportSize({ width: 375, height: 812 });
  await expect(table).toBeVisible();
  expect(
    await page.evaluate(
      () =>
        document.documentElement.scrollWidth -
        document.documentElement.clientWidth,
    ),
  ).toBeLessThanOrEqual(0);
  // A heading's tip opens inside the screen there too.
  await table.getByRole("button", { name: "What Distance means" }).click();
  await expect(tip).toHaveText(/.{20,}/);
  const tipBox = await tip.boundingBox();
  expect(tipBox).not.toBeNull();
  expect(tipBox?.x).toBeGreaterThanOrEqual(0);
  expect((tipBox?.x ?? 0) + (tipBox?.width ?? 0)).toBeLessThanOrEqual(375);
  expect(
    await page.evaluate(
      () =>
        document.documentElement.scrollWidth -
        document.documentElement.clientWidth,
    ),
  ).toBeLessThanOrEqual(0);
  await card.getByText("What to hold in a race").click();
  await expect(tip).toHaveCount(0);
  const box = await scroller.boundingBox();
  expect(box).not.toBeNull();
  expect(box?.x).toBeGreaterThanOrEqual(0);
  expect((box?.x ?? 0) + (box?.width ?? 0)).toBeLessThanOrEqual(375);
  await scroller.evaluate((el) => {
    el.scrollLeft = el.scrollWidth;
  });
  const pinned = await table
    .locator("tbody tr")
    .nth(2)
    .locator("th, td")
    .first()
    .boundingBox();
  expect(pinned?.x).toBeGreaterThanOrEqual((box?.x ?? 0) - 1);
  expect(pinned?.x).toBeLessThan((box?.x ?? 0) + 5);
});

test("a logged max heart rate gives each race its heart rate, and removing it takes them away", async ({
  page,
}) => {
  await clearMaxHeartRate(page);
  const day = dayFromToday(-3);

  await page.goto("/fitness?tab=data&open=thresholds");
  await page.getByLabel("Max heart rate (bpm)").fill("200");
  await page.getByLabel("Max heart rate date").fill(day);
  await expect(page.getByLabel("Max heart rate source")).toHaveValue(
    "highest recorded",
  );
  await page.getByRole("button", { name: "Log Max heart rate" }).click();
  await expect(
    page.getByText(`Max heart rate 200 bpm from ${day} logged and in use.`),
  ).toBeVisible({ timeout: 15_000 });

  const table = await openRacePaces(page);
  const card = page.getByRole("region", { name: "Race paces" });
  await expect(card).toContainText(
    /from a max of 200 bpm \(highest recorded, [A-Z][a-z]{2} \d{1,2}, \d{4}\)/,
  );
  // 200 × 0.94 is 188 at the finish of a marathon, and 200 × 0.98 is 196 at
  // the finish of a 5 km.
  const heartRate = (row: number) =>
    table.locator("tbody tr").nth(row).locator("th, td").nth(4);
  await expect(heartRate(9)).toHaveText(/^1\d\d → 188 est\.$/);
  await expect(heartRate(4)).toHaveText(/^1\d\d → 196 est\.$/);
  // A race of 3,200 m or less ends at the max.
  await expect(heartRate(2)).toHaveText(/200/);

  // On a phone every cell reads whole at some swipe position: none is wider
  // than the room beside the pinned Distance column. The heart rate of a
  // short race is the longest cell, and it exists only with a max logged.
  const desktop = page.viewportSize();
  const scroller = table.locator("xpath=..");
  for (const width of [402, 375, 320]) {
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

    // Swiped to the far right, the last column starts clear of Distance and
    // ends inside the table's box.
    await scroller.evaluate((el) => {
      el.scrollLeft = el.scrollWidth;
    });
    const box = await scroller.boundingBox();
    for (const row of [0, 2, 9]) {
      const cells = table.locator("tbody tr").nth(row).locator("th, td");
      const pin = await cells.first().boundingBox();
      const last = await cells.last().boundingBox();
      expect(pin && last && box).not.toBeNull();
      expect(last?.x ?? 0).toBeGreaterThanOrEqual(
        (pin?.x ?? 0) + (pin?.width ?? 0) - 0.5,
      );
      expect((last?.x ?? 0) + (last?.width ?? 0)).toBeLessThanOrEqual(
        (box?.x ?? 0) + (box?.width ?? 0) + 0.5,
      );
    }
    expect(
      await page.evaluate(
        () =>
          document.documentElement.scrollWidth -
          document.documentElement.clientWidth,
      ),
    ).toBeLessThanOrEqual(0);
  }
  if (desktop) await page.setViewportSize(desktop);

  // Removing the entry takes every estimate away again.
  await page.goto("/fitness?tab=data&open=thresholds");
  const remove = page.getByRole("button", {
    name: `Remove Max heart rate 200 bpm from ${day}`,
  });
  await remove.click();
  await expect(remove).toHaveCount(0);
  await openRacePaces(page);
  await expect(card).toContainText("No max heart rate is logged");
  await expect(card).not.toContainText("est.");
});

test("the Pace calculator lists the 1,500 m and the 3,200 m", async ({
  page,
}) => {
  await page.goto("/fitness?tab=calculators&open=calculator");
  const table = page.getByRole("table", { name: "Paces" });
  await expect(table).toBeVisible({ timeout: 15_000 });
  const labels = await table.locator("tbody tr > :first-child").allInnerTexts();
  // † marks a distance under 1,500 m. The 1,500 m is the first without it.
  expect(labels[labels.indexOf("1,500 m") - 1]).toBe("1,200 m †");
  expect(labels[labels.indexOf("3,200 m") + 1]).toBe("2 mile");
});
