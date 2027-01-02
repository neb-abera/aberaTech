import {
  expect,
  type Locator,
  type Page,
  type TestInfo,
  test,
} from "@playwright/test";
import {
  readFitnessState,
  restoreAfterFailure,
  restoreFitnessState,
} from "./fitness-state";

// /fitness as its owner uses it: the tabs live in the address, a Garmin
// export goes in through the Data tab and shows up as an activity, and a
// wrong file can be taken out again. Under `make e2e` the owner is signed in
// without Google (compose.yaml, Fitness__DevelopmentOwner). The activity
// uploaded here is removed after each test.

// The treadmill incline and the weight plan, typed or read from Lose It, are
// fields of the one settings record, and a save writes the record back. Side
// by side, one test's save could undo the other's, so this file's tests run
// in order.
test.describe.configure({ mode: "default" });
restoreAfterFailure();

test("what a failed test leaves is taken back", async ({ request }) => {
  const before = await readFitnessState(request);
  const day = new Date(Date.now() - 6 * 86_400_000).toISOString().slice(0, 10);
  const sent = [
    await request.post("/api/fitness/races", {
      data: {
        date: day,
        name: "e2e left behind",
        distanceMeters: 5000,
        seconds: 1500,
      },
    }),
    await request.post("/api/fitness/import", {
      data: Buffer.from(
        `Activity Type,Date,Title,Distance,Time,Avg HR,Max HR\nRunning,${day} 02:09:00,e2e left behind,5.00,00:31:20,150,160`,
      ),
    }),
    await request.post("/api/fitness/thresholds", {
      data: { kind: "lt-pace", value: 340, measuredOn: day },
    }),
    await request.post("/api/fitness/resting-rates", {
      data: { date: day, kcalPerDay: 1750 },
    }),
    await request.patch("/api/fitness/settings", {
      data: { heightCm: 181.5, goalWeightKg: 70 },
    }),
  ];
  expect(sent.map((answer) => answer.status() < 300)).toEqual(
    sent.map(() => true),
  );
  const left = await readFitnessState(request);
  expect(left.rows).toHaveLength(before.rows.length + 4);
  expect(left.settings).not.toEqual(before.settings);

  await restoreFitnessState(request, before);
  expect(await readFitnessState(request)).toEqual(before);
});

test("the open tab is in the address and survives a reload", async ({
  page,
}) => {
  await page.goto("/fitness");
  const tabs = page.getByRole("tablist", { name: "Fitness sections" });
  await expect(tabs).toBeVisible({ timeout: 15_000 });

  await expect(tabs.getByRole("tab")).toHaveText([
    "Goals",
    "Training",
    "Calculators",
    "Data",
    "Sources",
  ]);
  await tabs.getByRole("tab", { name: "Data" }).click();
  await expect(page).toHaveURL(/[?&]tab=data/);
  await page.reload();
  await expect(tabs.getByRole("tab", { name: "Data" })).toHaveAttribute(
    "aria-selected",
    "true",
  );

  await page.goBack();
  await expect(tabs.getByRole("tab", { name: "Goals" })).toHaveAttribute(
    "aria-selected",
    "true",
  );
});

// Neb, 2026-12-29: sections came back open on a refresh, from the browser's
// storage and from the address.
const sectionsOf = (page: Page) =>
  page.locator('[id^="part-"][aria-expanded]:visible');

// The Daniels plan is the one section that loads open, so today's run shows
// with no taps (Neb, 2026-12-30). A refresh opens it again.
const OPEN_AT_LOAD = "part-training-daniels-header";

async function expectAsLoaded(page: Page, count: number) {
  await expect(sectionsOf(page)).toHaveCount(count, { timeout: 15_000 });
  for (const section of await sectionsOf(page).all()) {
    const id = await section.getAttribute("id");
    await expect(section).toHaveAttribute(
      "aria-expanded",
      id === OPEN_AT_LOAD ? "true" : "false",
    );
  }
}

for (const [tab, count] of [
  ["training", 6],
  ["calculators", 6],
  ["data", 5],
] as const) {
  test(`every ${tab} section starts closed on a first visit and a refresh`, async ({
    page,
  }) => {
    await page.goto(`/fitness?tab=${tab}`);
    await expectAsLoaded(page, count);
    // Flip every section: the closed ones open, and the open one closes.
    // From the last to the first. A section grows for a moment after it opens,
    // and a click on a heading below it lands where the heading was.
    for (const section of (await sectionsOf(page).all()).reverse()) {
      const id = await section.getAttribute("id");
      await section.click();
      await expect(section).toHaveAttribute(
        "aria-expanded",
        id === OPEN_AT_LOAD ? "false" : "true",
      );
    }
    await page.reload();
    await expectAsLoaded(page, count);
  });
}

test("a link opens its section once, and a refresh or a return closes it", async ({
  page,
}) => {
  await page.goto("/fitness?tab=calculators&open=scale");
  const scale = page.getByRole("button", { name: "Pace scale" });
  await expect(scale).toHaveAttribute("aria-expanded", "true", {
    timeout: 15_000,
  });
  await expect(page).toHaveURL(/\/fitness\?tab=calculators$/);
  await page.reload();
  await expectAsLoaded(page, 6);

  await scale.click();
  await expect(scale).toHaveAttribute("aria-expanded", "true");
  await page.goto("/projects");
  await page.goBack();
  await expectAsLoaded(page, 6);
});

test.describe("importing a file", () => {
  const runName = (info: TestInfo) => `E2E run ${info.project.name}`;

  // A test that stops before it removes its run would leave the run on the
  // Goals tab for the tests after it.
  test.afterEach(async ({ page }, info) => {
    const { activities } = await (
      await page.request.get("/api/fitness/activities")
    ).json();
    for (const { id, name } of activities) {
      if (name === runName(info))
        await page.request.delete(`/api/fitness/activities/${id}`);
    }
  });

  test("a Garmin export becomes an activity, and a wrong one can be removed", async ({
    page,
  }, info) => {
    // Three days back at a time nobody trains, so it cannot collide with a
    // real row, and a name that says where it came from.
    const day = new Date(Date.now() - 3 * 86_400_000)
      .toISOString()
      .slice(0, 10);
    const name = runName(info);
    const csv = [
      "Activity Type,Date,Title,Distance,Time,Avg HR,Max HR",
      `Running,${day} 03:17:00,${name},5.00,00:25:00,150,170`,
    ].join("\n");

    await page.goto("/fitness?tab=data&open=intake");
    // Through the button, as the owner does. setInputFiles on the hidden
    // input passed while the button itself sent nothing in Chromium.
    const chooser = page.waitForEvent("filechooser");
    await page.getByRole("button", { name: "Choose files" }).click();
    await (await chooser).setFiles({
      name: "e2e-activities.csv",
      mimeType: "text/csv",
      buffer: Buffer.from(csv),
    });

    await expect(
      page.getByRole("alert").filter({ hasText: "e2e-activities.csv" }),
    ).toContainText(/1 activities, 1 new/);

    const remove = page.getByRole("button", {
      name: `Remove ${name} of ${day}`,
    });
    await expect(remove).toBeVisible();
    const row = page.getByRole("row").filter({ hasText: name });
    await expect(row).toContainText("run");
    await expect(row).toContainText("5.00 km");
    await expect(row).toContainText("150");

    page.once("dialog", (dialog) => dialog.accept());
    await remove.click();
    await expect(remove).toHaveCount(0);
  });

  test("the list keeps the imported run when its first read answers last", async ({
    page,
  }, info) => {
    const day = new Date(Date.now() - 3 * 86_400_000)
      .toISOString()
      .slice(0, 10);
    const name = runName(info);
    let release = () => {};
    const held = new Promise<void>((resolve) => {
      release = resolve;
    });
    let reads = 0;
    await page.route("**/api/fitness/activities", async (route) => {
      reads += 1;
      if (reads > 1) return route.continue();
      const before = await route.fetch();
      await held;
      await route.fulfill({ response: before });
    });

    await page.goto("/fitness?tab=data&open=intake");
    await expect.poll(() => reads).toBe(1);
    const chooser = page.waitForEvent("filechooser");
    await page.getByRole("button", { name: "Choose files" }).click();
    await (await chooser).setFiles({
      name: "e2e-late-list.csv",
      mimeType: "text/csv",
      buffer: Buffer.from(
        `Activity Type,Date,Title,Distance,Time,Avg HR,Max HR\nRunning,${day} 03:17:00,${name},5.00,00:25:00,150,170`,
      ),
    });
    const row = page.getByRole("row").filter({ hasText: name });
    await expect(row).toBeVisible();

    const late = page.waitForResponse("**/api/fitness/activities");
    release();
    await (await late).finished();
    await page.evaluate(
      () =>
        new Promise((done) => requestAnimationFrame(() => setTimeout(done))),
    );
    await expect(row).toBeVisible();
  });
});

// The Goals tab reads the synthetic workbook compose.yaml mounts in place of
// OneDrive (OneDrive__LocalWorkbookPath). Its groups and order are the
// athlete's, and each test keeps its own events.
test("the console opens on the workbook's goals, in its groups and order", async ({
  page,
}) => {
  await page.setViewportSize({ width: 1432, height: 900 });
  await page.goto("/fitness");

  const headings = page.getByRole("heading", { level: 2 });
  await expect(headings.first()).toHaveText("Lifetime goal", {
    timeout: 15_000,
  });
  await expect(headings).toHaveText([
    "Lifetime goal",
    "Run calculator",
    "Army Fitness Test",
    "FBI Physical Fitness Test",
    "Body composition",
    "Strength",
  ]);

  const aft = page.getByRole("region", { name: "Army Fitness Test" });
  const fbi = page.getByRole("region", { name: "FBI Physical Fitness Test" });
  await expect(
    aft.getByRole("rowheader", { name: /HR pushups/ }),
  ).toBeVisible();
  await expect(aft.getByRole("rowheader", { name: /^Push-ups/ })).toHaveCount(
    0,
  );
  await expect(fbi.getByRole("rowheader", { name: /^Push-ups/ })).toBeVisible();
  await expect(aft.getByText(/goal \d+ of 500 pts/)).toBeVisible();

  // When the forecasts were worked out, and from which workouts.
  await expect(page.getByTestId("modeled-at")).toHaveText(
    /^Modeled [A-Z][a-z]{2} \d{1,2}, \d{4}, \d{2}:\d{2} (AM|PM)( from workouts through [A-Z][a-z]{2} \d{1,2}, \d{4})?\.$/,
  );

  // All twenty goals within 1.2 desktop screens of the filing line above
  // them, at 900 px high. The span counts from the filing line, which is
  // one line before any filing and two after, so it holds whichever spec in
  // the run files first. Measured from the tab bar, Firefox read 1,225 px
  // once a filing existed. From the filing line on 2026-12-25 the twenty end
  // 993 px below it in Chromium, 981 px in Firefox, and 1,033 px in WebKit.
  const rows = page.getByRole("rowheader");
  await expect(rows).toHaveCount(20);
  const goalsTop = await page
    .getByTestId("filing-line")
    .evaluate((t) => t.getBoundingClientRect().bottom + window.scrollY);
  const bottoms = await rows.evaluateAll((cells) =>
    cells.map((c) => c.getBoundingClientRect().bottom + window.scrollY),
  );
  expect(Math.max(...bottoms) - goalsTop).toBeLessThan(900 * 1.2);
});

// On 2026-12-17 the Strength table ran past the card on an iPhone 17 Pro:
// its Forecast column read "For" and "hc". A tag never wrapped, so the Goal
// column was as wide as "Evoke SFAS-ready 250 lb ×5".
test("every goals table fits an iPhone screen without scrolling sideways", async ({
  page,
}) => {
  await page.setViewportSize({ width: 402, height: 874 });
  await page.goto("/fitness?tab=goals");
  const tables = page.locator("table[aria-labelledby]");
  await expect(tables.first()).toBeVisible({ timeout: 15_000 });
  await expect(page.getByRole("heading", { level: 2 })).toHaveCount(6);

  const sideways = await tables.evaluateAll((all) =>
    all.map((table) => {
      const box = table.parentElement as HTMLElement;
      const name = document.getElementById(
        table.getAttribute("aria-labelledby") ?? "",
      )?.textContent;
      return { name, over: box.scrollWidth - box.clientWidth };
    }),
  );
  expect(sideways.filter((t) => t.over > 0)).toEqual([]);

  // A tag that wraps grows around its lines. On 2026-12-18 the theme's 20 px
  // cap held seven wrapped tags to one line, and their words ran over the
  // goal above them.
  const spilled = await tables.evaluateAll((all) =>
    all.flatMap((table) =>
      [...table.querySelectorAll<HTMLElement>(".MuiChip-root")]
        .filter((chip) => {
          const label = chip.querySelector<HTMLElement>(".MuiChip-label");
          return label !== null && label.scrollHeight > chip.clientHeight + 1;
        })
        .map((chip) => chip.textContent),
    ),
  );
  expect(spilled).toEqual([]);
  const pageOver = await page.evaluate(
    () => document.documentElement.scrollWidth - window.innerWidth,
  );
  expect(pageOver).toBeLessThanOrEqual(0);
});

// The treadmill incline is a setting on the Data tab. The test brings its own
// treadmill run, because the console hides its cards while the log is empty,
// and removes the run and the setting before it ends, so the next run and the
// other specs start from 0%.
test("a treadmill incline is saved with its start date, read in the trend, and cleared", async ({
  page,
}, info) => {
  const day = new Date(Date.now() - 4 * 86_400_000).toISOString().slice(0, 10);
  const since = new Date(Date.now() - 5 * 86_400_000)
    .toISOString()
    .slice(0, 10);
  const name = `E2E treadmill ${info.project.name}`;
  const csv = [
    "Activity Type,Date,Title,Distance,Time,Avg HR,Max HR",
    `Treadmill Running,${day} 03:41:00,${name},5.00,00:31:20,150,160`,
  ].join("\n");

  await page.goto("/fitness?tab=data&open=intake");
  const chooser = page.waitForEvent("filechooser");
  await page.getByRole("button", { name: "Choose files" }).click();
  await (await chooser).setFiles({
    name: "e2e-treadmill.csv",
    mimeType: "text/csv",
    buffer: Buffer.from(csv),
  });
  await expect(
    page.getByRole("alert").filter({ hasText: "e2e-treadmill.csv" }),
    // A retry finds the run its first attempt left, so none is new.
  ).toContainText(/1 activities, [01] new/);
  // The import's refresh has landed. A press while it lands has its own test.
  await expect(
    page.getByRole("button", { name: `Remove ${name} of ${day}` }),
  ).toBeVisible({ timeout: 15_000 });

  // The card sits in its own section of the Data tab, which starts closed.
  await page
    .getByRole("button", { name: "Thresholds and treadmill incline" })
    .click();
  const card = page.locator(".MuiCard-root").filter({
    has: page.getByRole("heading", { name: "Treadmill incline" }),
  });
  await expect(card).toBeVisible({ timeout: 15_000 });

  await card.getByLabel("Incline (%)").fill("1");
  await card.getByLabel("Since").fill(since);
  await card.getByRole("button", { name: "Save incline" }).click();
  await expect(card.getByRole("alert")).toContainText(
    `Treadmill runs from ${since} on read at 1%.`,
  );
  // The training trends on the Training tab read the run at that incline.
  await page.goto("/fitness?tab=training&open=trends");
  const trends = page.getByRole("region", {
    name: "This week and your trends",
  });
  // The bottom line comes first, before any number.
  await expect(trends.locator("p").first()).toHaveText(
    /^(Fix first|Nothing needs fixing|Nothing to report yet)/,
    { timeout: 15_000 },
  );
  // Each trend is a closed row that shows its number.
  await trends.getByRole("button", { name: /^Easy pace at \d+ bpm/ }).click();
  await expect(
    page.getByText(/on an incline, read at their flat-equivalent pace/),
  ).toBeVisible({ timeout: 15_000 });
  await page.goto("/fitness?tab=data&open=thresholds");

  await card.getByRole("button", { name: "Clear" }).click();
  await expect(card.getByRole("alert")).toContainText("Incline cleared.");
  await expect(card.getByRole("button", { name: "Clear" })).toHaveCount(0);
  await expect(card.getByLabel("Incline (%)")).toHaveValue("");

  // The import list is in the Data tab's first section.
  const data = page.getByRole("button", {
    name: "Sync, latest activities, uploads, and logs",
  });
  if ((await data.getAttribute("aria-expanded")) === "false") {
    await data.click();
  }
  page.once("dialog", (dialog) => dialog.accept());
  const remove = page.getByRole("button", { name: `Remove ${name} of ${day}` });
  await remove.click();
  await expect(remove).toHaveCount(0);
});

// On 2027-01-01 a refresh landed while "Save incline" was pressed. What it
// brought in above the button pushed it 110 px down, the release fell outside
// it, and nothing was saved. The data now waits for the release.
test("a button pressed while fresh data arrives still takes the press", async ({
  page,
}, info) => {
  const day = new Date(Date.now() - 6 * 86_400_000).toISOString().slice(0, 10);
  const name = `E2E press ${info.project.name}`;
  await importRun(page, name, day);

  // The page's own reads are held back until the button is down.
  let holding = false;
  const held: (() => void)[] = [];
  await page.route("**/api/fitness/**", async (route) => {
    // WebKit loses an upload's file when a test passes the request on.
    if (route.request().method() !== "GET") return route.continue();
    const response = await route.fetch();
    if (holding) await new Promise<void>((resolve) => held.push(resolve));
    await route.fulfill({ response });
  });
  await page.goto("/fitness?tab=data&open=intake");
  await page
    .getByRole("button", { name: "Thresholds and treadmill incline" })
    .click();
  const card = page.locator(".MuiCard-root").filter({
    has: page.getByRole("heading", { name: "Treadmill incline" }),
  });
  const save = card.getByRole("button", { name: "Save incline" });
  await expect(save).toBeVisible({ timeout: 15_000 });
  await card.getByLabel("Incline (%)").fill("1");
  await card.getByLabel("Since").fill(day);

  // A second run comes in above the card, and the page reads again.
  const second = `${name} 2`;
  holding = true;
  const chooser = page.waitForEvent("filechooser");
  await page.getByRole("button", { name: "Choose files" }).click();
  await (await chooser).setFiles({
    name: "e2e-press.csv",
    mimeType: "text/csv",
    buffer: Buffer.from(
      [
        "Activity Type,Date,Title,Distance,Time,Avg HR,Max HR",
        `Running,${day} 17:12:00,${second},5.00,00:31:20,150,160`,
      ].join("\n"),
    ),
  });
  await expect(
    page.getByRole("alert").filter({ hasText: "e2e-press.csv" }),
  ).toContainText(/1 activities, [01] new/);
  await expect.poll(() => held.length).toBeGreaterThan(0);

  await save.scrollIntoViewIfNeeded();
  const before = await save.boundingBox();
  if (!before) throw new Error("no button");
  await page.mouse.move(before.x + 20, before.y + before.height / 2);
  await page.mouse.down();
  holding = false;
  for (const release of held.splice(0)) release();
  await page.waitForTimeout(700);
  expect((await save.boundingBox())?.y).toBe(before.y);
  await page.mouse.up();
  await expect(card.getByRole("alert")).toContainText(
    `Treadmill runs from ${day} on read at 1%.`,
  );

  await card.getByRole("button", { name: "Clear" }).click();
  await expect(card.getByRole("alert")).toContainText("Incline cleared.");
  await removeRun(page, second, day);
  await removeRun(page, name, day);
});

// The lifetime goal, the 3200 m in 9:30, opens on its own page like any
// other: the goal, where he is, and a forecast read over five years with no
// due date. On 2026-12-18 the fixture had no 3200 m row, so this page went
// untested on the iPhone.
test("the lifetime 3200 m goal opens on its page with a five year forecast", async ({
  page,
}) => {
  await page.goto("/fitness?tab=goals");
  const lifetime = page.getByRole("region", { name: "Lifetime goal" });
  await expect(lifetime).toBeVisible({ timeout: 15_000 });

  // The run goals pinned to it carry a brand blue chip: primary dark,
  // hsl(210, 100%, 35%), in light mode and primary light, hsl(210, 100%,
  // 65%), in dark mode. A label left in the theme's gray read as a plain
  // tag on 2026-12-19.
  // Engines round the HSL to RGB a unit apart, so each channel may be off
  // by one.
  const near = async (target: Locator, property: string, rgb: number[]) => {
    await expect
      .poll(async () => {
        const value = await target.evaluate(
          (el, p) => getComputedStyle(el).getPropertyValue(p),
          property,
        );
        const got = (value.match(/\d+/g) ?? []).slice(0, 3).map(Number);
        return (
          got.length === 3 && got.every((c, i) => Math.abs(c - rgb[i]) <= 1)
        );
      })
      .toBe(true);
  };
  for (const [mode, blue] of [
    ["light", [0, 89, 179]],
    ["dark", [77, 166, 255]],
  ] as const) {
    // MUI keeps the choice in localStorage. The last script added wins.
    await page.addInitScript((m) => localStorage.setItem("mui-mode", m), mode);
    await page.reload();
    await expect(page.locator("html")).toHaveAttribute(
      "data-mui-color-scheme",
      mode,
    );
    const chip = page.getByText("pinned to 3200 m goal").first();
    await expect(chip).toBeVisible({ timeout: 15_000 });
    await near(chip, "color", [...blue]);
    await near(chip.locator("xpath=.."), "border-top-color", [...blue]);
  }

  await lifetime
    .getByRole("button", { name: /^3200 m/ })
    .first()
    .click();

  const goal = page.getByRole("region", { name: "Goal", exact: true });
  await expect(goal).toBeVisible({ timeout: 15_000 });
  await expect(goal.getByRole("textbox").first()).toHaveValue("9:30");
  await expect(
    page.getByRole("region", { name: "Where you are", exact: true }),
  ).toBeVisible();
  const forecast = page.getByRole("region", { name: "Forecast", exact: true });
  await expect(forecast.getByText("In 5 years", { exact: true })).toBeVisible();
  // The sentence sits inside "How it is worked out", closed at first.
  await forecast.getByText("How it is worked out").click();
  await expect(forecast.getByTestId("forecast-reach")).toBeVisible();
  await expect(forecast.getByTestId("forecast-reach")).toHaveText(
    /^A lifetime goal, with no due date\./,
  );

  // The page fits an iPhone screen too.
  await page.setViewportSize({ width: 402, height: 874 });
  const overflow = await page.evaluate(
    () => document.documentElement.scrollWidth - window.innerWidth,
  );
  expect(overflow).toBeLessThanOrEqual(0);
});

// With CSS theme variables, MUI's provider hands useTheme() the palette of
// the scheme the site opens in, whatever the page shows
// (createCssVarsProvider.js, MUI 9.6.0), and this site opens in dark. On
// 2026-12-31 the forecast's charts read theme.palette in script. In light
// mode the field mixed its cells into the dark card color, the sentence over
// it read "Brighter is faster", and the labels were the dark scheme's gray.
// The colors are measured as each engine paints them. The checks are soft, so
// one run names every chart that is wrong.
test("the forecast's charts draw the chosen scheme's colors, light and dark", async ({
  page,
}) => {
  for (const mode of ["light", "dark"] as const) {
    // MUI keeps the choice in localStorage. The last script added wins.
    await page.addInitScript((m) => localStorage.setItem("mui-mode", m), mode);
    await page.goto("/fitness?tab=calculators&open=projection");
    await expect(page.locator("html")).toHaveAttribute(
      "data-mui-color-scheme",
      mode,
    );
    for (const part of ["Where the time goes", "Two at once"]) {
      const title = page.getByRole("button", { name: part });
      await expect(title).toBeVisible({ timeout: 15_000 });
      if ((await title.getAttribute("aria-expanded")) === "false") {
        await title.click();
      }
    }
    const field = page.locator(TWO_AT_ONCE);
    await expect(field.first()).toBeVisible({ timeout: 15_000 });
    await expect(
      page.locator('svg[aria-label^="Race time moved by each factor"]'),
    ).toBeVisible();

    await expect
      .soft(page.getByText(/^(Darker|Brighter) is faster\./), `${mode} scheme`)
      // The race time is the answer here, so the field draws no line and the
      // sentence names none.
      .toHaveText(
        `${mode === "light" ? "Darker" : "Brighter"} is faster. Pick a point on the field to move both factors there.`,
      );

    const painted = await field.first().evaluate(
      (svg, shade) => {
        type Rgba = [number, number, number, number];
        const canvas = document.createElement("canvas");
        canvas.width = 1;
        canvas.height = 1;
        const context = canvas.getContext("2d", { willReadFrequently: true });
        if (!context) throw new Error("no 2d canvas");
        // The browser parses the color, whatever syntax the style uses.
        const parse = (css: string): Rgba => {
          context.clearRect(0, 0, 1, 1);
          context.fillStyle = "#000";
          context.fillStyle = css;
          context.fillRect(0, 0, 1, 1);
          const [r, g, b, a] = context.getImageData(0, 0, 1, 1).data;
          return [r, g, b, a / 255];
        };
        const over = (top: Rgba, under: Rgba): Rgba => [
          top[0] * top[3] + under[0] * (1 - top[3]),
          top[1] * top[3] + under[1] * (1 - top[3]),
          top[2] * top[3] + under[2] * (1 - top[3]),
          1,
        ];
        const luminance = ([r, g, b]: Rgba) => {
          const linear = (c: number) => {
            const v = c / 255;
            return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4;
          };
          return 0.2126 * linear(r) + 0.7152 * linear(g) + 0.0722 * linear(b);
        };
        const root = getComputedStyle(document.documentElement);
        const scheme = (name: string) =>
          parse(root.getPropertyValue(`--template-palette-${name}`));

        // What is behind the field: the page color, then each box around it.
        let card = scheme("background-default");
        const around: Element[] = [];
        for (let el = svg.parentElement; el; el = el.parentElement) {
          around.unshift(el);
        }
        for (const el of around) {
          card = over(parse(getComputedStyle(el).backgroundColor), card);
        }
        // A cell's share of blue is in its fill: 86% at the fastest, 12% at
        // the slowest.
        const cells = [...svg.querySelectorAll("rect")].flatMap((rect) => {
          const share = /(\d+)%/.exec(rect.getAttribute("fill") ?? "");
          return share ? [{ rect, share: Number(share[1]) }] : [];
        });
        cells.sort((a, b) => a.share - b.share);
        const light = (rect: Element) =>
          luminance(over(parse(getComputedStyle(rect).fill), card));

        // Every label on every chart of the page is one of the scheme's
        // colors, as the page's own variables give them. An accent word is
        // the accent's dark shade on the light page and its light shade on the
        // dark one (AccentWord.tsx).
        const allowed = [
          "text-primary",
          "text-secondary",
          "text-disabled",
          `primary-${shade}`,
          `success-${shade}`,
          `warning-${shade}`,
        ].map(scheme);
        const strays = new Set<string>();
        for (const text of document.querySelectorAll("svg text")) {
          const ink = parse(getComputedStyle(text).fill);
          const known = allowed.some(
            (color) =>
              color.slice(0, 3).every((c, i) => Math.abs(c - ink[i]) <= 1) &&
              Math.abs(color[3] - ink[3]) <= 0.01,
          );
          if (!known) {
            strays.add(
              `${text.closest("svg")?.getAttribute("aria-label")}: ${getComputedStyle(text).fill}`,
            );
          }
        }
        return {
          cells: cells.length,
          slowest: light(cells[0].rect),
          fastest: light(cells[cells.length - 1].rect),
          card: luminance(card),
          labels: document.querySelectorAll("svg text").length,
          strays: [...strays],
        };
      },
      mode === "light" ? "dark" : "light",
    );
    expect(painted.cells).toBeGreaterThan(100);
    // An empty database draws 17.
    expect(painted.labels).toBeGreaterThan(10);
    // The slowest cell is nearly the card. The fastest stands off it.
    expect
      .soft(
        Math.abs(painted.slowest - painted.card),
        `${mode} scheme: the slowest cell is nearer the card than the fastest`,
      )
      .toBeLessThan(Math.abs(painted.fastest - painted.card));
    if (mode === "light") {
      expect
        .soft(painted.fastest, "light scheme: the fastest cell is darker")
        .toBeLessThan(painted.slowest);
    } else {
      expect
        .soft(painted.fastest, "dark scheme: the fastest cell is brighter")
        .toBeGreaterThan(painted.slowest);
    }
    expect
      .soft(painted.strays, `${mode} scheme: labels in another scheme's color`)
      .toEqual([]);
  }
});

/** Picks the scheme from the bar's menu, as a visitor does, with no reload. */
async function pickScheme(page: Page, mode: "light" | "dark") {
  await page.getByRole("button", { name: "Color scheme" }).first().click();
  await page
    .getByRole("menuitem", { name: mode === "light" ? "Light" : "Dark" })
    .click();
  await expect(page.locator("html")).toHaveAttribute(
    "data-mui-color-scheme",
    mode,
  );
}

/** The Two at once field. Its label names both of its factors. */
const TWO_AT_ONCE =
  'svg[aria-label^="Predicted race time over"][aria-label*=" and "]';

/**
 * Sets a target that the Two at once field holds, so the field draws the
 * target's line. The field's range is the two ends of its color key. A target
 * faster than every time on the field draws no line.
 */
async function targetOnTheField(page: Page) {
  const field = page.locator(TWO_AT_ONCE);
  // Solving for the weekly hours takes them off the field's axes.
  await expect(field).toHaveAttribute("aria-label", /over date and /, {
    timeout: 15_000,
  });
  const times = (
    await field
      .locator("text")
      .filter({ hasText: /^(Fastest|Slowest) \d+:\d\d$/ })
      .allTextContents()
  ).map((said) => {
    const [minutes, seconds] = said.split(" ")[1].split(":").map(Number);
    return minutes * 60 + seconds;
  });
  const middle = Math.round((Math.min(...times) + Math.max(...times)) / 2);
  const clock = `${Math.floor(middle / 60)}:${String(middle % 60).padStart(2, "0")}`;
  const box = page.getByLabel("Target time");
  await box.fill(clock);
  await box.blur();
  await expect(
    field.locator("text").filter({ hasText: /^target / }),
  ).toHaveText(`target ${clock}`, { timeout: 15_000 });
  // The line is drawn in segments. WebKit reports a segment a tenth of a pixel
  // long as hidden, so the check counts them.
  await expect
    .poll(() => field.locator('path[fill="none"][stroke-width="2.5"]').count())
    .toBeGreaterThan(0);
}

async function openRow(title: Locator) {
  await expect(title).toBeVisible({ timeout: 15_000 });
  // A click that lands while the row above is still opening is lost, so the
  // row is clicked until it says it is open.
  await expect(async () => {
    if ((await title.getAttribute("aria-expanded")) === "false") {
      await title.click();
    }
    await expect(title).toHaveAttribute("aria-expanded", "true", {
      timeout: 1_000,
    });
  }).toPass({ timeout: 15_000 });
}

const MONTHLY_TREND =
  "Monthly median heart-rate-normalized pace, faster on top";

/**
 * The monthly chart waits for two months of runs, and opens on request. A
 * click that lands while a row above is still opening is lost, so the button
 * is clicked until the chart shows.
 */
async function showMonthlyTrend(page: Page, trends: Locator) {
  const anyway = trends.getByRole("button", { name: "Show anyway" });
  const chart = page.getByRole("img", { name: MONTHLY_TREND, exact: true });
  await expect(anyway.or(chart)).toBeVisible({ timeout: 15_000 });
  await expect(async () => {
    if (await anyway.isVisible()) await anyway.click();
    await expect(chart).toBeVisible({ timeout: 1_000 });
  }).toPass({ timeout: 15_000 });
}

/**
 * Every fill and stroke the chart sets is one of the scheme's colors, as the
 * engine paints it.
 */
async function expectSchemeColors(page: Page, mode: string, label: string) {
  const chart = page.getByRole("img", { name: label, exact: true });
  await expect(chart).toBeVisible({ timeout: 15_000 });
  const paint = await chart.evaluate((svg) => {
    const canvas = document.createElement("canvas");
    canvas.width = 1;
    canvas.height = 1;
    const context = canvas.getContext("2d", { willReadFrequently: true });
    if (!context) throw new Error("no 2d canvas");
    // The browser parses the color, whatever syntax the style uses.
    const parse = (css: string) => {
      context.clearRect(0, 0, 1, 1);
      context.fillStyle = "#000";
      context.fillStyle = css;
      context.fillRect(0, 0, 1, 1);
      return Array.from(context.getImageData(0, 0, 1, 1).data);
    };
    const root = getComputedStyle(document.documentElement);
    const scheme = [
      "text-primary",
      "text-secondary",
      "text-disabled",
      "primary-main",
      "success-main",
      "warning-main",
      // A line that a word names takes the word's shade.
      "accentText-primary",
      "accentText-success",
      "accentText-warning",
      "divider",
      "background-paper",
    ].map((name) => parse(root.getPropertyValue(`--template-palette-${name}`)));
    let marks = 0;
    const strays = new Set<string>();
    for (const mark of svg.querySelectorAll("*")) {
      for (const paint of ["fill", "stroke"] as const) {
        const set = mark.getAttribute(paint);
        if (!set || set === "none" || set === "transparent") continue;
        marks += 1;
        const painted = getComputedStyle(mark)[paint];
        const ink = parse(painted);
        // A see-through color loses up to 3 of 255 a channel on the canvas.
        if (!scheme.some((c) => c.every((v, i) => Math.abs(v - ink[i]) <= 3))) {
          strays.add(`${mark.tagName} ${paint} ${painted}`);
        }
      }
    }
    return { marks, strays: [...strays] };
  });
  expect(paint.marks, `${label}: colors set`).toBeGreaterThan(2);
  expect
    .soft(paint.strays, `${mode} scheme, ${label}: another scheme's color`)
    .toEqual([]);
}

// The charts the test above does not reach read the palette the same way. The
// approach chart shows once the forecast solves for something other than the
// race time.
test("the approach chart draws the chosen scheme's colors, light and dark", async ({
  page,
}) => {
  await page.goto("/fitness?tab=calculators&open=projection");
  await page.getByRole("combobox", { name: "Solve for" }).click();
  await page.getByRole("option", { name: "Weekly hours" }).click();
  await openRow(page.getByRole("button", { name: "The approach" }));
  for (const mode of ["light", "dark"] as const) {
    await pickScheme(page, mode);
    await expectSchemeColors(
      page,
      mode,
      "Predicted race time over the coming months, with its 80% interval",
    );
  }
});

// The trends are empty with no activity on file, so the test brings a run and
// removes it.
test("the training trends' charts draw the chosen scheme's colors, light and dark", async ({
  page,
}, info) => {
  // WebKit took 29.5 s here on 2026-12-31 with other jobs on the machine,
  // against 3.5 s on Chromium. The default limit is 30 s.
  test.setTimeout(90_000);
  const day = new Date(Date.now() - 6 * 86_400_000).toISOString().slice(0, 10);
  const name = `E2E colors ${info.project.name}`;
  await importRun(page, name, day);

  await page.goto("/fitness?tab=training&open=trends");
  const trends = page.getByRole("region", {
    name: "This week and your trends",
  });
  await openRow(trends.getByRole("button", { name: /^Endurance/ }));
  await openRow(trends.getByRole("button", { name: /^Training load/ }));
  await openRow(trends.getByRole("button", { name: /^Easy pace at \d+ bpm/ }));
  await showMonthlyTrend(page, trends);

  for (const mode of ["light", "dark"] as const) {
    await pickScheme(page, mode);
    await trends.getByRole("button", { name: "Rolling" }).click();
    await expectSchemeColors(
      page,
      mode,
      "Rolling seven-day and 28-day endurance minutes",
    );
    await trends.getByRole("button", { name: "By week" }).click();
    await expectSchemeColors(page, mode, "Weekly endurance minutes");
    await expectSchemeColors(
      page,
      mode,
      "Daily training load over the last 28 days",
    );
    await expectSchemeColors(page, mode, MONTHLY_TREND);
  }
  await removeRun(page, name, day);
});

/**
 * Every word on the chart is 12 px or more on the screen, inside the drawing,
 * and clear of every other word. On 2027-01-01 a chart drawn 720 wide was
 * shrunk to a phone, and its 11 px words were 4 px there.
 */
async function expectWordsFit(chart: Locator, about: string) {
  await expect(chart).toBeVisible({ timeout: 15_000 });
  const faults = () =>
    chart.evaluate((svg) => {
      const edge = svg.getBoundingClientRect();
      const zoom = edge.width / (svg as SVGSVGElement).viewBox.baseVal.width;
      const words = [...svg.querySelectorAll("text")].map((text) => ({
        said: text.textContent ?? "",
        px: Number.parseFloat(getComputedStyle(text).fontSize) * zoom,
        box: text.getBoundingClientRect(),
      }));
      const found: string[] = [];
      for (const [i, { said, px, box }] of words.entries()) {
        if (px < 11.9) found.push(`"${said}" is ${px.toFixed(1)} px`);
        if (box.left < edge.left - 1 || box.right > edge.right + 1)
          found.push(`"${said}" runs past the side`);
        if (box.top < edge.top - 2 || box.bottom > edge.bottom + 2)
          found.push(`"${said}" runs past the top or the bottom`);
        for (const other of words.slice(i + 1)) {
          const across =
            Math.min(box.right, other.box.right) -
            Math.max(box.left, other.box.left);
          const down =
            Math.min(box.bottom, other.box.bottom) -
            Math.max(box.top, other.box.top);
          // A line of 12 px type stands 15 px tall, with room above its caps.
          if (across > 0 && down > 3)
            found.push(`"${said}" touches "${other.said}"`);
        }
      }
      return found;
    });
  await expect
    .poll(() => chart.locator("text").count(), { timeout: 15_000 })
    .toBeGreaterThan(1);
  // The chart is drawn again once it has measured its card.
  await expect.soft
    .poll(faults, { message: about, timeout: 3_000 })
    .toEqual([]);
}

/**
 * Every word the chart draws is 4.5 to 1 or more against what the engine
 * paints behind it. A chart that leaves out one of the `named` words fails, so
 * no chart passes for lack of its accent labels.
 */
async function expectReadableWords(
  chart: Locator,
  about: string,
  named: RegExp[] = [],
) {
  await expect(chart).toBeVisible({ timeout: 15_000 });
  const words = await chart.evaluate((svg) => {
    type Rgba = [number, number, number, number];
    const canvas = document.createElement("canvas");
    canvas.width = 1;
    canvas.height = 1;
    const context = canvas.getContext("2d", { willReadFrequently: true });
    if (!context) throw new Error("no 2d canvas");
    // The browser parses the color, whatever syntax the style uses.
    const parse = (css: string): Rgba => {
      context.clearRect(0, 0, 1, 1);
      context.fillStyle = "#000";
      context.fillStyle = css;
      context.fillRect(0, 0, 1, 1);
      const [r, g, b, a] = context.getImageData(0, 0, 1, 1).data;
      return [r, g, b, a / 255];
    };
    const over = (top: Rgba, under: Rgba): Rgba => [
      top[0] * top[3] + under[0] * (1 - top[3]),
      top[1] * top[3] + under[1] * (1 - top[3]),
      top[2] * top[3] + under[2] * (1 - top[3]),
      1,
    ];
    const luminance = ([r, g, b]: Rgba) => {
      const linear = (c: number) => {
        const v = c / 255;
        return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4;
      };
      return 0.2126 * linear(r) + 0.7152 * linear(g) + 0.0722 * linear(b);
    };
    // An element's opacity with every ancestor's, up to the chart.
    const opacity = (el: Element) => {
      let all = 1;
      for (
        let at: Element | null = el;
        at && at !== svg.parentElement;
        at = at.parentElement
      ) {
        all *= Number.parseFloat(getComputedStyle(at).opacity);
      }
      return all;
    };
    const root = getComputedStyle(document.documentElement);
    const page = parse(
      root.getPropertyValue("--template-palette-background-default"),
    );
    const found: { said: string; ratio: number }[] = [];
    for (const text of svg.querySelectorAll("text")) {
      const said = (text.textContent ?? "").trim();
      if (!said) continue;
      text.scrollIntoView({ block: "center", inline: "center" });
      const box = text.getBoundingClientRect();
      if (box.width === 0) continue;
      // What the engine painted under the word's middle, lowest first.
      const stack = document.elementsFromPoint(
        box.left + box.width / 2,
        box.top + box.height / 2,
      );
      const at = stack.findIndex((el) => el.closest("text") === text);
      let behind = page;
      for (const el of stack.slice(at + 1).reverse()) {
        const style = getComputedStyle(el);
        let paint: Rgba;
        if (el instanceof SVGGeometryElement) {
          paint = parse(style.fill === "none" ? "transparent" : style.fill);
          paint[3] *= Number.parseFloat(style.fillOpacity) * opacity(el);
        } else if (el instanceof SVGElement) {
          continue;
        } else {
          paint = parse(style.backgroundColor);
        }
        behind = over(paint, behind);
      }
      const style = getComputedStyle(text);
      const ink = parse(style.fill);
      ink[3] *= Number.parseFloat(style.fillOpacity) * opacity(text);
      const [light, dark] = [
        luminance(over(ink, behind)),
        luminance(behind),
      ].sort((a, b) => b - a);
      found.push({ said, ratio: (light + 0.05) / (dark + 0.05) });
    }
    return found;
  });
  expect(words.length, `${about}: words drawn`).toBeGreaterThan(0);
  for (const name of named) {
    expect(
      words.some((word) => name.test(word.said)),
      `${about}: draws ${name}`,
    ).toBe(true);
  }
  expect
    .soft(
      [
        ...new Set(
          words
            .filter((word) => word.ratio < 4.5)
            .map((word) => `${word.said}: ${word.ratio.toFixed(2)} to 1`),
        ),
      ],
      `${about}: words under 4.5 to 1`,
    )
    .toEqual([]);
}

// The scheme's main accent is a line's color. As 11 px words on 2026-12-31 it
// measured 2.72 to 1 for "target" and 4.04 to 1 for the seven-day label on
// the light page, under the 4.5 to 1 that WCAG 2.2 asks of small text.
test("every word on the forecast's charts stands out from the page, light and dark", async ({
  page,
}) => {
  // WebKit took 23.9 s here on 2026-12-31 with other jobs on the machine.
  test.setTimeout(90_000);
  await page.goto("/fitness?tab=calculators&open=projection");
  // The forecast opens solving for the race time, which draws the fitness
  // curve. Solving for a factor replaces it with the target's line.
  for (const mode of ["light", "dark"] as const) {
    await pickScheme(page, mode);
    await expectReadableWords(
      page.locator('svg[aria-label^="Projected VDOT over the coming months"]'),
      `${mode} scheme, projected fitness`,
    );
  }
  await page.getByRole("combobox", { name: "Solve for" }).click();
  await page.getByRole("option", { name: "Weekly hours" }).click();
  for (const part of ["Where the time goes", "Two at once", "The approach"]) {
    await openRow(page.getByRole("button", { name: part }));
  }
  await targetOnTheField(page);
  for (const mode of ["light", "dark"] as const) {
    await pickScheme(page, mode);
    await expectReadableWords(
      page.locator('svg[aria-label^="Race time moved by each factor"]'),
      `${mode} scheme, where the time goes`,
    );
    await expectReadableWords(
      page.locator(TWO_AT_ONCE),
      `${mode} scheme, two at once`,
      [/^target \d+:\d\d$/],
    );
    await expectReadableWords(
      page.locator('svg[aria-label$="with its 80% interval"]'),
      `${mode} scheme, the approach`,
      [/^target$/],
    );
  }
  for (const width of [393, 1280]) {
    await page.setViewportSize({ width, height: 852 });
    for (const label of [
      '^="Race time moved by each factor"',
      '^="Predicted race time over"][aria-label*=" and "',
      '$="with its 80% interval"',
    ]) {
      await expectWordsFit(
        page.locator(`svg[aria-label${label}]`),
        `${width} px, ${label}`,
      );
    }
  }
  await page.getByRole("combobox", { name: "Solve for" }).click();
  await page.getByRole("option", { name: "Race time" }).click();
  for (const width of [393, 1280]) {
    await page.setViewportSize({ width, height: 852 });
    await expectWordsFit(
      page.locator('svg[aria-label^="Projected VDOT over the coming months"]'),
      `${width} px, projected fitness`,
    );
  }
});

test("every word on the training trends' charts stands out from the page, light and dark", async ({
  page,
}, info) => {
  // WebKit ran out of the default 30 s here on 2026-12-31 with other jobs on
  // the machine, while it removed its run.
  test.setTimeout(90_000);
  const day = new Date(Date.now() - 6 * 86_400_000).toISOString().slice(0, 10);
  const name = `E2E words ${info.project.name}`;
  await importRun(page, name, day);

  await page.goto("/fitness?tab=training&open=trends");
  const trends = page.getByRole("region", {
    name: "This week and your trends",
  });
  await openRow(trends.getByRole("button", { name: /^Endurance/ }));
  await openRow(trends.getByRole("button", { name: /^Training load/ }));
  await openRow(trends.getByRole("button", { name: /^Easy pace at \d+ bpm/ }));
  await showMonthlyTrend(page, trends);

  const chart = (label: string) =>
    page.getByRole("img", { name: label, exact: true });
  for (const mode of ["light", "dark"] as const) {
    await pickScheme(page, mode);
    await trends.getByRole("button", { name: "Rolling" }).click();
    await expectReadableWords(
      chart("Rolling seven-day and 28-day endurance minutes"),
      `${mode} scheme, rolling minutes`,
      [/^7 d \d+m$/],
    );
    await trends.getByRole("button", { name: "By week" }).click();
    await expectReadableWords(
      chart("Weekly endurance minutes"),
      `${mode} scheme, weekly minutes`,
    );
    await expectReadableWords(
      chart("Daily training load over the last 28 days"),
      `${mode} scheme, training load`,
    );
    await expectReadableWords(
      chart(MONTHLY_TREND),
      `${mode} scheme, monthly pace`,
    );
  }
  for (const width of [393, 1280]) {
    await page.setViewportSize({ width, height: 852 });
    for (const label of [
      "Weekly endurance minutes",
      "Daily training load over the last 28 days",
      MONTHLY_TREND,
    ])
      await expectWordsFit(chart(label), `${width} px, ${label}`);
    await trends.getByRole("button", { name: "Rolling" }).click();
    await expectWordsFit(
      chart("Rolling seven-day and 28-day endurance minutes"),
      `${width} px, rolling minutes`,
    );
    await trends.getByRole("button", { name: "By week" }).click();
  }
  await removeRun(page, name, day);
});

type Word = {
  said: string;
  ratio: number;
  ink: string;
  behind: string;
  /** In a control that is switched off. */
  off: boolean;
};

/**
 * Every word under `root` that a reader can see, with its contrast against
 * what the engine paints behind it. Under a gradient, the stop that leaves the
 * word faintest counts. A word in front of a picture reads 0, since the
 * picture's colors are not in the styles.
 */
async function wordsOn(root: Locator): Promise<Word[]> {
  return root.evaluate((top) => {
    type Rgba = [number, number, number, number];
    const canvas = document.createElement("canvas");
    canvas.width = 1;
    canvas.height = 1;
    const context = canvas.getContext("2d", { willReadFrequently: true });
    if (!context) throw new Error("no 2d canvas");
    // The browser parses the color, whatever syntax the style uses.
    const parse = (css: string): Rgba => {
      context.clearRect(0, 0, 1, 1);
      context.fillStyle = "#000";
      context.fillStyle = css;
      context.fillRect(0, 0, 1, 1);
      const [r, g, b, a] = context.getImageData(0, 0, 1, 1).data;
      return [r, g, b, a / 255];
    };
    const over = (above: Rgba, under: Rgba): Rgba => [
      above[0] * above[3] + under[0] * (1 - above[3]),
      above[1] * above[3] + under[1] * (1 - above[3]),
      above[2] * above[3] + under[2] * (1 - above[3]),
      1,
    ];
    const luminance = ([r, g, b]: Rgba) => {
      const linear = (c: number) => {
        const v = c / 255;
        return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4;
      };
      return 0.2126 * linear(r) + 0.7152 * linear(g) + 0.0722 * linear(b);
    };
    const contrast = (a: Rgba, b: Rgba) => {
      const [light, dark] = [luminance(a), luminance(b)].sort((x, y) => y - x);
      return (light + 0.05) / (dark + 0.05);
    };
    // An element's opacity with every ancestor's.
    const opacity = (el: Element) => {
      let all = 1;
      for (let at: Element | null = el; at; at = at.parentElement) {
        all *= Number.parseFloat(getComputedStyle(at).opacity);
      }
      return all;
    };
    const show = (c: Rgba) =>
      `rgb(${c.slice(0, 3).map(Math.round).join(", ")})`;
    const page = parse(
      getComputedStyle(document.documentElement).getPropertyValue(
        "--template-palette-background-default",
      ),
    );
    const found: Word[] = [];
    const walker = document.createTreeWalker(top, NodeFilter.SHOW_TEXT);
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
      const said = (node.textContent ?? "").trim();
      const el = node.parentElement;
      if (!said || !el) continue;
      if (el.closest("script, style, noscript, title, desc")) continue;
      if (!el.checkVisibility({ visibilityProperty: true })) continue;
      const drawn = el.closest("text") ?? el;
      drawn.scrollIntoView({ block: "center", inline: "center" });
      const range = document.createRange();
      range.selectNodeContents(node);
      const box =
        el instanceof SVGElement
          ? drawn.getBoundingClientRect()
          : [...range.getClientRects()].find(
              (rect) => rect.width > 1 && rect.height > 1,
            );
      // A word kept for screen readers alone is a pixel wide.
      if (!box || box.width <= 1) continue;
      // What the engine painted at the word's middle, top first.
      const stack = document.elementsFromPoint(
        box.left + box.width / 2,
        box.top + box.height / 2,
      );
      const style = getComputedStyle(el);
      let at = stack.findIndex((layer) => layer === el || layer === drawn);
      if (at < 0) {
        // Covered, clipped, or scrolled out of its box. A word that takes no
        // pointer is drawn on top of everything at its middle.
        if (style.pointerEvents !== "none") continue;
        at = 0;
      }
      const svg = el instanceof SVGElement;
      const ink = parse(svg ? style.fill : style.color);
      ink[3] *= (svg ? Number.parseFloat(style.fillOpacity) : 1) * opacity(el);
      // A legend that only holds a field's notch open is see-through.
      if (ink[3] === 0) continue;
      // The lightest and the darkest of what can be behind the word.
      let behind: Rgba[] = [page];
      let picture = false;
      for (const layer of stack.slice(at).reverse()) {
        const paint = getComputedStyle(layer);
        let colors: Rgba[];
        if (layer instanceof SVGGeometryElement) {
          const fill = parse(
            paint.fill === "none" ? "transparent" : paint.fill,
          );
          fill[3] *= Number.parseFloat(paint.fillOpacity) * opacity(layer);
          colors = [fill];
        } else if (layer instanceof SVGElement) {
          continue;
        } else {
          colors = [parse(paint.backgroundColor)];
          if (paint.backgroundImage.includes("url(")) picture = true;
          const stops = paint.backgroundImage.match(/rgba?\([^)]*\)/g);
          if (stops) colors.push(...stops.map(parse));
        }
        const next = behind
          .flatMap((under) => colors.map((color) => over(color, under)))
          .sort((a, b) => luminance(a) - luminance(b));
        behind = [next[0], next[next.length - 1]];
      }
      const worst = behind
        .map((under) => ({ under, ratio: contrast(over(ink, under), under) }))
        .sort((a, b) => a.ratio - b.ratio)[0];
      found.push({
        said: said.slice(0, 60),
        ratio: picture ? 0 : worst.ratio,
        ink: svg ? style.fill : style.color,
        behind: picture ? "a picture" : show(worst.under),
        off:
          el.closest(':disabled, [aria-disabled="true"], .Mui-disabled') !==
          null,
      });
    }
    return found;
  });
}

const faintWords = (words: Word[]) => [
  ...new Set(
    words
      .filter((word) => word.ratio < 4.5)
      .map(
        (word) =>
          `${word.said}: ${word.ratio.toFixed(2)} to 1, ${word.ink} on ${word.behind}`,
      ),
  ),
];

// The load ratio's verdict is written in an accent: green in the safe band,
// amber when ramping or well below, red on a spike. On 2026-12-31 the green
// measured 2.36 to 1 and the amber 2.72 to 1 on the light page, and the red
// 3.21 to 1 on the dark page. The summary's ratio is set here, so each of the
// four verdicts shows.
test("the load verdict is 4.5 to 1 or more in each of its colors, light and dark", async ({
  page,
}, info) => {
  test.setTimeout(120_000);
  // The row waits for a run in the log.
  const day = new Date(Date.now() - 8 * 86_400_000).toISOString().slice(0, 10);
  const name = `E2E verdict ${info.project.name}`;
  await importRun(page, name, day);
  let ratio = 1;
  await page.route("**/api/fitness/summary", async (route) => {
    const response = await route.fetch();
    const summary = await response.json();
    summary.durability.acwr = ratio;
    await route.fulfill({ response, json: summary });
  });
  const verdicts = [
    [1, "in the safe band"],
    [1.4, "ramping"],
    [0.5, "well below your usual"],
    [1.6, "spike"],
  ] as const;
  for (const [acwr, label] of verdicts) {
    ratio = acwr;
    await page.goto("/fitness?tab=training&open=trends");
    const trends = page.getByRole("region", {
      name: "This week and your trends",
    });
    await openRow(trends.getByRole("button", { name: /^Training load/ }));
    // The row's own line ends in the verdict too. This is the colored one.
    const verdict = trends.getByText(
      new RegExp(`^[\\d.]+ against [\\d.]+, ${label}$`),
    );
    await expect(verdict).toBeVisible({ timeout: 15_000 });
    for (const mode of ["light", "dark"] as const) {
      await pickScheme(page, mode);
      const words = await wordsOn(verdict);
      expect(words.length, `${mode} scheme, "${label}": words read`).toBe(1);
      expect
        .soft(faintWords(words), `${mode} scheme, "${label}" under 4.5 to 1`)
        .toEqual([]);
    }
  }
  await page.unroute("**/api/fitness/summary");
  await removeRun(page, name, day);
});

const FITNESS_TABS = [
  "goals",
  "training",
  "calculators",
  "data",
  "sources",
] as const;

// Every word on every fitness tab, with each section open, in both schemes.
// The one exception: a control that is switched off. WCAG 2.2 success
// criterion 1.4.3 sets no minimum for an inactive control, and the theme
// grays those words on purpose.
// On 2026-12-31 the quality label on a planned run (Q1, Q2) measured 3.65 to 1
// in both schemes, and "Today" beside a planned run 4.04 to 1 on the light
// page. A state this walk does not reach, such as a scored forecast, is held
// by the source rule in schemePalette.test.ts.
test("every word on each fitness tab is 4.5 to 1 or more, light and dark", async ({
  page,
}, info) => {
  test.setTimeout(300_000);
  // An empty log shows no accent word. A run brings the trends, and a load
  // of 1.6 times the usual brings "spike", the red that measured 3.21 to 1.
  const day = new Date(Date.now() - 10 * 86_400_000).toISOString().slice(0, 10);
  const name = `E2E walk ${info.project.name}`;
  await importRun(page, name, day);
  await page.route("**/api/fitness/summary", async (route) => {
    const response = await route.fetch();
    const summary = await response.json();
    summary.durability.acwr = 1.6;
    await route.fulfill({ response, json: summary });
  });
  await page.goto("/fitness");
  const tabs = page.getByRole("tablist", { name: "Fitness sections" });
  await expect(tabs).toBeVisible({ timeout: 15_000 });
  for (const mode of ["light", "dark"] as const) {
    await pickScheme(page, mode);
    for (const tab of FITNESS_TABS) {
      await page.goto(`/fitness?tab=${tab}`);
      await expect(tabs).toBeVisible({ timeout: 15_000 });
      // A section can hold sections and rows, so open until none is closed.
      // A click before the page hydrates opens nothing, so this tries again.
      const closed = page.locator(
        '[id^="part-"][aria-expanded="false"]:visible, .MuiAccordionSummary-root[aria-expanded="false"]:visible',
      );
      await expect(async () => {
        for (let i = (await closed.count()) - 1; i >= 0; i -= 1) {
          await closed.nth(i).click({ timeout: 2_000 });
        }
        expect(await closed.count()).toBe(0);
      }).toPass({ timeout: 30_000 });
      await page.waitForLoadState("networkidle");
      await expect(
        page.locator(
          ".MuiCollapse-root:not(.MuiCollapse-entered):not(.MuiCollapse-hidden)",
        ),
      ).toHaveCount(0);
      const words = await wordsOn(page.locator("body"));
      expect(
        words.length,
        `${mode} scheme, ${tab} tab: words read`,
        // The Training tab of an empty log holds 38 text nodes.
      ).toBeGreaterThan(20);
      expect
        .soft(
          faintWords(words.filter((word) => !word.off)),
          `${mode} scheme, ${tab} tab: words under 4.5 to 1`,
        )
        .toEqual([]);
      if (mode === "light") continue;
      const size = page.viewportSize();
      await page.setViewportSize({ width: 402, height: 874 });
      await expect.soft
        .poll(() => page.evaluate(indentedRows), {
          message: `${tab} tab at 402 px: rows whose next line is indented`,
          timeout: 3_000,
        })
        .toEqual([]);
      expect
        .soft(
          await page.evaluate(looseDates),
          `${tab} tab: dates a line may break inside`,
        )
        .toEqual([]);
      if (size) await page.setViewportSize(size);
    }
  }
  await page.unroute("**/api/fitness/summary");
  await removeRun(page, name, day);
});

/**
 * Dates such as 2030-01-31 that a line may break inside. Whether one does
 * depends on the words before it, so this asks if it could.
 */
function looseDates(): string[] {
  const found: string[] = [];
  const walk = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  while (walk.nextNode()) {
    const text = walk.currentNode.textContent ?? "";
    const date = /\d{4}-\d\d-\d\d/.exec(text);
    const around = walk.currentNode.parentElement;
    if (!date || !around?.checkVisibility() || around.closest("svg")) continue;
    if (getComputedStyle(around).whiteSpace.includes("nowrap")) continue;
    found.push(text.slice(Math.max(0, date.index - 24), date.index + 10));
  }
  return found;
}

/**
 * Rows that wrap and start a later line to the right of their first. On
 * 2027-01-01 "Monotony" sat 24 px right of the figure over it on an iPhone.
 */
function indentedRows(): string[] {
  const found: string[] = [];
  for (const row of document.querySelectorAll(".MuiStack-root")) {
    const style = getComputedStyle(row);
    if (style.flexWrap !== "wrap" || style.flexDirection !== "row") continue;
    const items = [...row.children]
      .map((item) => item.getBoundingClientRect())
      .filter((box) => box.width > 0);
    let bottom = Number.NEGATIVE_INFINITY;
    const starts: number[] = [];
    for (const box of items) {
      if (box.top >= bottom - 1) starts.push(box.left);
      bottom = Math.max(bottom, box.bottom);
    }
    if (starts.some((left) => left - starts[0] > 1))
      found.push((row.textContent ?? "").slice(0, 60));
  }
  return found;
}

/**
 * The chart draws a line in the color of the word that names it, and the line
 * is 3 to 1 or more against the page and against a card, which WCAG 2.2
 * success criterion 1.4.11 asks of a graphic.
 */
async function expectWordAndLineShareAColor(
  chart: Locator,
  word: RegExp,
  about: string,
) {
  await expect(chart).toBeVisible({ timeout: 15_000 });
  const drawn = await chart.evaluate((svg, source) => {
    const canvas = document.createElement("canvas");
    canvas.width = 1;
    canvas.height = 1;
    const context = canvas.getContext("2d", { willReadFrequently: true });
    if (!context) throw new Error("no 2d canvas");
    const parse = (css: string) => {
      context.clearRect(0, 0, 1, 1);
      context.fillStyle = "#000";
      context.fillStyle = css;
      context.fillRect(0, 0, 1, 1);
      return Array.from(context.getImageData(0, 0, 1, 1).data);
    };
    const luminance = ([r, g, b]: number[]) => {
      const linear = (c: number) => {
        const v = c / 255;
        return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4;
      };
      return 0.2126 * linear(r) + 0.7152 * linear(g) + 0.0722 * linear(b);
    };
    const contrast = (a: number[], b: number[]) => {
      const [light, dark] = [luminance(a), luminance(b)].sort((x, y) => y - x);
      return (light + 0.05) / (dark + 0.05);
    };
    const named = new RegExp(source);
    const text = [...svg.querySelectorAll("text")].find((t) =>
      named.test((t.textContent ?? "").trim()),
    );
    if (!text) return null;
    const ink = parse(getComputedStyle(text).fill);
    const root = getComputedStyle(document.documentElement);
    const surfaces = ["default", "paper"].map((name) =>
      parse(root.getPropertyValue(`--template-palette-background-${name}`)),
    );
    const strokes = [
      ...new Set(
        [...svg.querySelectorAll("line, path, polyline")]
          .map((mark) => getComputedStyle(mark).stroke)
          .filter((stroke) => stroke !== "none"),
      ),
    ];
    return {
      ink: getComputedStyle(text).fill,
      strokes,
      shared: strokes.some((stroke) =>
        parse(stroke).every((v, i) => v === ink[i]),
      ),
      lowest: Math.min(...surfaces.map((surface) => contrast(ink, surface))),
    };
  }, word.source);
  expect(drawn, `${about}: draws ${word}`).not.toBeNull();
  if (!drawn) return;
  expect
    .soft(
      drawn.shared,
      `${about}: the word is ${drawn.ink}, and the lines are ${drawn.strokes.join(", ")}`,
    )
    .toBe(true);
  expect
    .soft(drawn.lowest, `${about}: the line against the page and a card`)
    .toBeGreaterThanOrEqual(3);
}

// On 2026-12-31 the approach chart's "target" was dark brown on the light page
// and its dashed line orange, and the rolling chart's "7 d" a darker blue than
// its line. A word and the line it names are one thing to the reader.
test("a chart's word and the line it names share one color, light and dark", async ({
  page,
}, info) => {
  test.setTimeout(120_000);
  const day = new Date(Date.now() - 6 * 86_400_000).toISOString().slice(0, 10);
  const name = `E2E lines ${info.project.name}`;
  await importRun(page, name, day);

  await page.goto("/fitness?tab=calculators&open=projection");
  await page.getByRole("combobox", { name: "Solve for" }).click();
  await page.getByRole("option", { name: "Weekly hours" }).click();
  await openRow(page.getByRole("button", { name: "Two at once" }));
  await openRow(page.getByRole("button", { name: "The approach" }));
  await targetOnTheField(page);
  for (const mode of ["light", "dark"] as const) {
    await pickScheme(page, mode);
    await expectWordAndLineShareAColor(
      page.locator('svg[aria-label$="with its 80% interval"]'),
      /^target$/,
      `${mode} scheme, the approach`,
    );
    await expectWordAndLineShareAColor(
      page.locator(TWO_AT_ONCE),
      /^target \d+:\d\d$/,
      `${mode} scheme, two at once`,
    );
    // The line's shade differs by scheme, and on the light page it is a dark
    // gold. The sentence over the field names the line by no color.
    await expect(
      page.getByText(/is every combination that hits your target exactly/),
      `${mode} scheme, the sentence over the field`,
    ).toHaveText(/\. The line is every combination that hits your target/);
  }

  await page.goto("/fitness?tab=training&open=trends");
  const trends = page.getByRole("region", {
    name: "This week and your trends",
  });
  await openRow(trends.getByRole("button", { name: /^Endurance/ }));
  await trends.getByRole("button", { name: "Rolling" }).click();
  for (const mode of ["light", "dark"] as const) {
    await pickScheme(page, mode);
    await expectWordAndLineShareAColor(
      page.getByRole("img", {
        name: "Rolling seven-day and 28-day endurance minutes",
        exact: true,
      }),
      /^7 d \d+m$/,
      `${mode} scheme, rolling minutes`,
    );
  }
  await removeRun(page, name, day);
});

/**
 * The box a hover or a tap opens on a chart is the chosen scheme's card: its
 * fill is the scheme's paper, its words the scheme's text, and the words are
 * 4.5 to 1 or more on it.
 */
async function expectReadoutInScheme(page: Page, about: string) {
  const readout = page.getByTestId("hover-readout");
  await expect(readout).toBeVisible();
  const box = await readout.evaluate((group) => {
    const canvas = document.createElement("canvas");
    canvas.width = 1;
    canvas.height = 1;
    const context = canvas.getContext("2d", { willReadFrequently: true });
    if (!context) throw new Error("no 2d canvas");
    const parse = (css: string) => {
      context.clearRect(0, 0, 1, 1);
      context.fillStyle = "#000";
      context.fillStyle = css;
      context.fillRect(0, 0, 1, 1);
      return Array.from(context.getImageData(0, 0, 1, 1).data);
    };
    const luminance = ([r, g, b]: number[]) => {
      const linear = (c: number) => {
        const v = c / 255;
        return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4;
      };
      return 0.2126 * linear(r) + 0.7152 * linear(g) + 0.0722 * linear(b);
    };
    const root = getComputedStyle(document.documentElement);
    const scheme = (name: string) =>
      parse(root.getPropertyValue(`--template-palette-${name}`));
    const same = (a: number[], b: number[]) =>
      a.every((v, i) => Math.abs(v - b[i]) <= 3);
    const rect = group.querySelector("rect");
    const texts = [...group.querySelectorAll("text")];
    if (!rect || texts.length === 0) return null;
    const fill = getComputedStyle(rect).fill;
    const inks = [...new Set(texts.map((t) => getComputedStyle(t).fill))];
    const lowest = Math.min(
      ...inks.map((ink) => {
        const [light, dark] = [
          luminance(parse(ink)),
          luminance(parse(fill)),
        ].sort((x, y) => y - x);
        return (light + 0.05) / (dark + 0.05);
      }),
    );
    return {
      fill,
      inks,
      onPaper: same(parse(fill), scheme("background-paper")),
      inText: inks.every((ink) => same(parse(ink), scheme("text-primary"))),
      lowest,
    };
  });
  expect(box, `${about}: a box with words`).not.toBeNull();
  if (!box) return;
  expect.soft(box.onPaper, `${about}: the box is ${box.fill}`).toBe(true);
  expect
    .soft(box.inText, `${about}: the words are ${box.inks.join(", ")}`)
    .toBe(true);
  expect
    .soft(box.lowest, `${about}: the words against the box`)
    .toBeGreaterThanOrEqual(4.5);
}

// Neb, 2026-12-31, on his iPhone: the box that a tap opens on the Pace scale
// stayed dark in light mode. Every chart draws the one box (HoverReadout), and
// it read the palette of the scheme the site opens in.
test("the box a hover opens on a chart is the chosen scheme's card, light and dark", async ({
  page,
}, info) => {
  test.setTimeout(120_000);
  // The load chart waits for a run in the log.
  const day = new Date(Date.now() - 9 * 86_400_000).toISOString().slice(0, 10);
  const name = `E2E hover ${info.project.name}`;
  await importRun(page, name, day);
  await page.goto("/fitness?tab=training&open=trends");
  const trends = page.getByRole("region", {
    name: "This week and your trends",
  });
  await openRow(trends.getByRole("button", { name: /^Training load/ }));
  const load = page.getByRole("img", {
    name: "Daily training load over the last 28 days",
    exact: true,
  });
  await expect(
    load.locator('xpath=ancestor::*[contains(@class, "MuiCollapse-root")][1]'),
  ).toHaveClass(/MuiCollapse-entered/);
  for (const mode of ["light", "dark"] as const) {
    await pickScheme(page, mode);
    await load.hover();
    await expectReadoutInScheme(page, `${mode} scheme, training load`);
  }

  await page.goto("/fitness?tab=calculators&open=scale");
  const scale = page.locator('svg[aria-label^="Running pace scale"]');
  await expect(scale.getByText("Easy pace").first()).toBeVisible({
    timeout: 15_000,
  });
  for (const mode of ["light", "dark"] as const) {
    await pickScheme(page, mode);
    // The box opens over the rail. The middle of the drawing is past it.
    // The second rail is the running range. The box's own clear rectangle
    // lies over the rail, so the pointer is moved with no hit check, once
    // the scheme menu's backdrop has left the page.
    await expect(page.locator("#color-scheme-menu")).toHaveCount(0);
    await scale.locator("[data-rail]").last().hover({ force: true });
    await expectReadoutInScheme(page, `${mode} scheme, the Pace scale`);
  }
  await removeRun(page, name, day);
});

// A filing keeps what every model said today, read only, and shows it under
// each goal's live Forecast. Filings are never deleted, so a second run on
// the same database files again over the first.
test("a filing keeps today's forecasts, read only, under each goal", async ({
  page,
  request,
}) => {
  await page.goto("/fitness?tab=goals");
  const line = page.getByTestId("filing-line");
  await expect(line).toBeVisible({ timeout: 15_000 });

  const filed = page.waitForResponse(
    (r) =>
      r.url().endsWith("/api/fitness/predictions/filings") &&
      r.request().method() === "POST",
  );
  await line
    .getByRole("button", { name: /^File (predictions|again)$/ })
    .click();
  expect((await filed).status()).toBe(200);
  await expect(line).toContainText("Filed predictions");
  await expect(line.getByRole("button", { name: "File again" })).toBeVisible();

  const lifetime = page.getByRole("region", { name: "Lifetime goal" });
  await lifetime
    .getByRole("button", { name: /^3200 m/ })
    .first()
    .click();
  const block = page.getByRole("region", {
    name: "Filed prediction",
    exact: true,
  });
  await expect(block).toBeVisible({ timeout: 15_000 });
  await expect(block.getByTestId("filed-block")).toContainText("read only");

  // No route changes or removes a filing.
  const [first] = (await (
    await request.get("/api/fitness/predictions/filings")
  ).json()) as { id: string }[];
  const removed = await request.delete(
    `/api/fitness/predictions/filings/${first.id}`,
  );
  expect([404, 405]).toContain(removed.status());

  await page.setViewportSize({ width: 402, height: 874 });
  const overflow = await page.evaluate(
    () => document.documentElement.scrollWidth - window.innerWidth,
  );
  expect(overflow).toBeLessThanOrEqual(0);
  // On an iPhone the plan table scrolls inside its own box. Before, it
  // widened the goal panel past the card, and a swipe slid every block.
  const card = await lifetime.boundingBox();
  const filedBox = await block.boundingBox();
  expect(card && filedBox).toBeTruthy();
  expect(filedBox!.x + filedBox!.width).toBeLessThanOrEqual(
    card!.x + card!.width + 1,
  );
});

// The trends section is empty with no activity on file, so a test that reads it
// brings a run of its own and takes it away again.
test("the goals hold still while the filed predictions load, and a failed read says so", async ({
  page,
}) => {
  // Slow filings: from the first frame a goal is drawn, it never moves.
  await page.route("**/api/fitness/predictions/filings", async (route) => {
    await new Promise((done) => setTimeout(done, 1500));
    await route.continue();
  });
  await page.addInitScript(() => {
    const w = window as unknown as { tops: number[] };
    w.tops = [];
    const tick = () => {
      const goal = [...document.querySelectorAll("button")].find(
        (b) => b.textContent === "Bodyweight",
      );
      if (goal)
        w.tops.push(
          Math.round(goal.getBoundingClientRect().top + window.scrollY),
        );
      requestAnimationFrame(tick);
    };
    requestAnimationFrame(tick);
  });
  await page.goto("/fitness?tab=goals");
  const goal = page.getByRole("button", { name: "Bodyweight", exact: true });
  await expect(goal).toBeVisible({ timeout: 15_000 });
  await page.waitForTimeout(2000);
  const tops = await page.evaluate(
    () => (window as unknown as { tops: number[] }).tops,
  );
  expect([...new Set(tops)]).toHaveLength(1);

  // A failed read is named, and Try again reads the filings.
  await page.unroute("**/api/fitness/predictions/filings");
  await page.route("**/api/fitness/predictions/filings", (route) =>
    route.fulfill({ status: 503, body: "" }),
  );
  await page.reload();
  const failed = page.getByText(/The filed predictions did not load/);
  await expect(failed).toBeVisible({ timeout: 15_000 });
  await expect(page.getByTestId("filing-line")).toHaveCount(0);
  await page.unroute("**/api/fitness/predictions/filings");
  await page.getByRole("button", { name: "Try again" }).click();
  await expect(page.getByTestId("filing-line")).toBeVisible();
  await expect(failed).toHaveCount(0);

  // On an iPhone the button beside the line holds its own label.
  await page.setViewportSize({ width: 402, height: 874 });
  await page.route("**/api/fitness/predictions/filings", (route) =>
    route.fulfill({ json: [] }),
  );
  await page.reload();
  const file = page.getByRole("button", { name: "File predictions" });
  await expect(file).toBeVisible({ timeout: 15_000 });
  const spill = await file.evaluate((button) => {
    const label = document.createRange();
    label.selectNodeContents(button);
    const text = label.getBoundingClientRect();
    const box = button.getBoundingClientRect();
    return Math.max(box.top - text.top, text.bottom - box.bottom);
  });
  expect(spill).toBeLessThanOrEqual(0);
});

async function importRun(
  page: Page,
  name: string,
  date: string,
  sport = "Running",
) {
  await page.goto("/fitness?tab=data&open=intake");
  const chooser = page.waitForEvent("filechooser");
  await page.getByRole("button", { name: "Choose files" }).click();
  await (await chooser).setFiles({
    name: "e2e-run.csv",
    mimeType: "text/csv",
    buffer: Buffer.from(
      [
        "Activity Type,Date,Title,Distance,Time,Avg HR,Max HR",
        `${sport},${date} 05:12:00,${name},5.00,00:31:20,150,160`,
      ].join("\n"),
    ),
  });
  await expect(
    page.getByRole("alert").filter({ hasText: "e2e-run.csv" }),
    // A retry finds the run its first attempt left, so none is new.
  ).toContainText(/1 activities, [01] new/);
}

async function removeRun(page: Page, name: string, date: string) {
  await page.goto("/fitness?tab=data&open=intake");
  page.once("dialog", (dialog) => dialog.accept());
  const remove = page.getByRole("button", {
    name: `Remove ${name} of ${date}`,
  });
  await remove.click();
  await expect(remove).toHaveCount(0);
}

// On 2027-01-01, on an iPhone, the race table kept its remove button past
// the right edge until a sideways swipe, and a fitness page left open in a
// second tab kept its old numbers after a race was entered in the first.
test("a row's remove button is in view on a phone, and a page shown again rereads its numbers", async ({
  page,
  context,
}, testInfo) => {
  const name = `e2e in view ${Date.now()}`;
  const day = "2025-01-04";
  const removeRace = page.getByRole("button", {
    name: `Remove ${name} of ${day}`,
  });
  /** How far the button and its table are outside the screen, and what a tap on the button hits. */
  const inView = (button: Locator) =>
    button.evaluate((el) => {
      // Up and down only, clear of the app bar. A sideways scroll would hide
      // the defect.
      const at = el.getBoundingClientRect();
      window.scrollBy({
        top: at.top - window.innerHeight / 2,
        behavior: "instant",
      });
      const box = el.getBoundingClientRect();
      const hit = document.elementFromPoint(
        box.left + box.width / 2,
        box.top + box.height / 2,
      );
      const cells = [
        ...(el.closest("table")?.querySelectorAll("th, td") ?? []),
      ];
      let scrolled = 0;
      for (let up = el.parentElement; up; up = up.parentElement) {
        scrolled += up.scrollLeft;
      }
      return {
        pastRight: Math.max(0, Math.round(box.right - window.innerWidth)),
        pastLeft: Math.max(0, Math.round(-box.left)),
        scrolled,
        tapLands: hit !== null && el.contains(hit),
        cellsPast: cells.filter((cell) => {
          const at = cell.getBoundingClientRect();
          return at.left < 0 || at.right > window.innerWidth;
        }).length,
      };
    });
  const seen = {
    pastRight: 0,
    pastLeft: 0,
    scrolled: 0,
    tapLands: true,
    cellsPast: 0,
  };

  await page.setViewportSize({ width: 402, height: 874 });
  await page.goto("/fitness?tab=data&open=efforts");
  await page.getByLabel("Time (m:ss or h:mm:ss)").fill("59:00");
  await page.getByLabel("Date run").fill(day);
  await page.getByLabel("Name (optional)").fill(name);
  await page.getByRole("button", { name: "Enter race" }).click();
  await expect(removeRace).toBeVisible({ timeout: 15_000 });
  // The owner's first look is the table at its left edge.
  await page
    .getByRole("table")
    .filter({ has: removeRace })
    .evaluate((table) => {
      (table.parentElement as HTMLElement).scrollLeft = 0;
    });
  expect(await inView(removeRace)).toEqual(seen);

  // A second tab, open before the race is removed, follows it once shown.
  const second = await context.newPage();
  await second.goto("/fitness?tab=data&open=efforts");
  const there = second.getByRole("row").filter({ hasText: name });
  await expect(there).toBeVisible({ timeout: 15_000 });

  await removeRace.click();
  await expect(removeRace).toHaveCount(0);
  await expect(there).toBeVisible();
  await second.evaluate(() =>
    document.dispatchEvent(new Event("visibilitychange")),
  );
  await expect(there).toHaveCount(0, { timeout: 15_000 });
  await second.close();

  // A second run with the same start is not imported, so each engine has its
  // own day, and a retry finds the run by the same name.
  const engine = testInfo.project.name;
  const run = `e2e in view run ${engine}`;
  const runDay = `2025-02-0${1 + ["owner-chromium", "owner-firefox", "owner-webkit"].indexOf(engine)}`;
  await importRun(page, run, runDay);
  const removeActivity = page.getByRole("button", {
    name: `Remove ${run} of ${runDay}`,
  });
  await expect(removeActivity).toBeVisible({ timeout: 15_000 });
  await page
    .getByRole("table")
    .filter({ has: removeActivity })
    .evaluate((table) => {
      (table.parentElement as HTMLElement).scrollLeft = 0;
    });
  expect(await inView(removeActivity)).toEqual(seen);
  await removeRun(page, run, runDay);

  // A ruck's load box keeps the width of its number, and starts its column.
  const ruck = `e2e in view ruck ${engine}`;
  const ruckDay = runDay.replace("2025-02", "2025-03");
  await importRun(page, ruck, ruckDay, "Rucking");
  const load = page.getByLabel(`Load for ${ruck} of ${ruckDay}`);
  await expect(load).toBeVisible({ timeout: 15_000 });
  const box = await load.evaluate((el) => {
    const cell = el.closest("td") as HTMLElement;
    const start =
      cell.getBoundingClientRect().left +
      Number.parseFloat(getComputedStyle(cell).paddingLeft);
    return {
      width: el.clientWidth,
      indent: Math.round(el.getBoundingClientRect().left - start),
    };
  });
  await removeRun(page, ruck, ruckDay);
  expect(box).toEqual({ width: 48, indent: 0 });
});

// On 2027-01-01 an iPhone drew the end of "Goals tab week: 7 h run, 0 h
// strength" under the menu's arrow, and both lines of "Lock this prediction"
// across the button's border.
test("the forecast's week menu and lock button hold their words on a phone", async ({
  page,
}) => {
  const name = `e2e words fit ${Date.now()}`;
  const day = "2025-01-06";
  await page.setViewportSize({ width: 402, height: 874 });
  await page.goto("/fitness?tab=data&open=efforts");
  await page.getByLabel("Time (m:ss or h:mm:ss)").fill("59:00");
  await page.getByLabel("Date run").fill(day);
  await page.getByLabel("Name (optional)").fill(name);
  await page.getByRole("button", { name: "Enter race" }).click();
  const removeRace = page.getByRole("button", {
    name: `Remove ${name} of ${day}`,
  });
  await expect(removeRace).toBeVisible({ timeout: 15_000 });

  /** How far the words run past the room their box leaves them, in px. */
  const overrun = (box: Locator) =>
    box.evaluate((el) => {
      const words = document.createRange();
      words.selectNodeContents(el);
      const text = words.getBoundingClientRect();
      const outer = el.getBoundingClientRect();
      const arrow = el.parentElement?.querySelector("svg");
      const right = arrow?.getBoundingClientRect().left ?? outer.right;
      const past = (by: number) => Math.max(0, Math.round(by));
      return {
        sideways: past(text.right - right),
        up: past(outer.top - text.top),
        down: past(text.bottom - outer.bottom),
      };
    });
  const held = { sideways: 0, up: 0, down: 0 };

  await page.goto("/fitness?tab=calculators&open=projection");
  const week = page.getByRole("combobox", { name: "Start from" });
  await expect(week).toBeVisible({ timeout: 15_000 });
  await week.click();
  const options = page.getByRole("option");
  // The menu's choices come a moment after the tap. Read too early on
  // 2027-01-02, the list was empty, and the test left its race on file.
  await expect(options.first()).toBeVisible();
  const labels = await options.allTextContents();
  const longest = labels.reduce((a, b) => (b.length > a.length ? b : a));
  await options.filter({ hasText: longest }).click();
  await expect(week).toHaveText(longest);
  expect.soft(await overrun(week), "week menu").toEqual(held);

  const lock = page.getByRole("button", { name: "Lock this prediction" });
  await expect(lock).toBeVisible({ timeout: 15_000 });
  expect.soft(await overrun(lock), "lock button").toEqual(held);

  await page.goto("/fitness?tab=data&open=efforts");
  await removeRace.click();
  await expect(removeRace).toHaveCount(0);
});

// The weight plan is an input on the bodyweight goal page. The Bodyweight
// forecast reads it with the weigh-ins since it began, and shows its
// arithmetic. The test logs its own weigh-ins and clears the plan and the
// goal weight before it ends.
test("a weight plan is saved, and the Bodyweight forecast shows its date and arithmetic", async ({
  page,
  browser,
}, info) => {
  // Five page loads. Firefox took 31 s here on 2027-01-01 with other jobs on
  // the machine, against 15 s on Chromium. The default limit is 30 s.
  test.setTimeout(90_000);
  const iso = (daysAgo: number) =>
    new Date(Date.now() - daysAgo * 86_400_000).toISOString().slice(0, 10);
  const began = iso(21);
  const name = `E2E weight ${info.project.name}`;
  await importRun(page, name, iso(3));

  // A goal weight and two weigh-ins three weeks apart: 80.5 kg, then 79.2 kg.
  const patched = await page.request.patch("/api/fitness/settings", {
    data: { goalWeightKg: 71.67 },
  });
  expect(patched.status()).toBe(204);
  for (const [date, weightKg] of [
    [began, 80.5],
    [iso(0), 79.2],
  ] as const) {
    const logged = await page.request.post("/api/fitness/body-metrics", {
      data: { date, weightKg, bodyFatPercent: null },
    });
    expect(logged.ok()).toBe(true);
  }

  // The weight plan is an input on the bodyweight goal page.
  await page.goto("/fitness?tab=goals");
  const goal = page.getByRole("button", { name: "Bodyweight", exact: true });
  await goal.click({ timeout: 15_000 });
  // The goal page grows as it opens. A click inside it before then is
  // scrolled to within the growing box, and the row slides from under it.
  const detail = page.locator(`#${await goal.getAttribute("aria-controls")}`);
  await expect(
    page.locator(".MuiCollapse-entered").filter({ has: detail }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Weight plan", exact: true }).click();
  const card = page.getByRole("region", { name: "Weight plan" });
  await expect(card).toBeVisible({ timeout: 15_000 });
  await expect(card).toContainText("stops at 71.7 kg");

  await card.getByLabel("Loss (kg a week)").fill("0.68");
  await card.getByLabel("Began").fill(began);
  await card.getByRole("button", { name: "Save weight plan" }).click();
  await expect(card.getByRole("alert")).toContainText(
    `Saved. 0.68 kg a week from ${began} to 71.7 kg.`,
  );

  // The goal page reads the goals again, and its forecast follows the plan.
  await expect(
    page.getByRole("button", { name: "Forecast for Bodyweight" }),
  ).toHaveText(/\d+%/, { timeout: 15_000 });
  await expect(page.getByTestId("forecast-reach")).toHaveText(
    /^Projected to reach [\d.]+ kg on [A-Z][a-z]{2}, [A-Z][a-z]{2} \d{1,2}, \d{4}\./,
  );
  await expect(page.getByTestId("forecast-model")).toContainText(
    "Your stated weight plan and the weigh-ins since it began",
  );
  // The arithmetic sits inside "How it is worked out", closed at first.
  await page.getByText("How it is worked out").click();
  await page.getByText("Show the arithmetic").click();
  await expect(
    page.getByRole("cell", { name: "Less early water", exact: true }),
  ).toBeVisible();
  await expect(
    page.getByRole("cell", { name: /^Reaches [\d.]+ kg$/ }),
  ).toBeVisible();
  const reach = await page.getByTestId("forecast-reach").innerText();
  const [, month, day, year] =
    / on \w{3}, (\w{3}) (\d{1,2}), (\d{4})/.exec(reach) ?? [];

  // The Weight row on the Training tab gives the same date, and opens a chart
  // of the three paths to the goal.
  await page.goto("/fitness?tab=training&open=trends");
  const trends = page.getByRole("region", {
    name: "This week and your trends",
  });
  const row = trends.getByRole("button", { name: /^Weight/ });
  await expect(row).toContainText(
    /Trend [\d.]+ kg, 71\.7 kg about \d+ \w+( \d{4})? at [\d.]+ kg a week/,
    { timeout: 15_000 },
  );
  await row.click();
  await expect(
    trends.getByRole("img", { name: /three paths to 71\.7 kg$/ }),
  ).toBeVisible();
  const rates = trends.getByRole("table", { name: "When 71.7 kg is reached" });
  await expect(rates.getByRole("row")).toHaveCount(4);
  await expect(rates.getByRole("row", { name: /^Expected/ })).toContainText(
    `${day} ${month} ${year}`,
  );
  await expect(rates.getByRole("row", { name: /^Plan/ })).toContainText("0.68");
  await expect(rates.getByRole("row", { name: /^Scale so far/ })).toBeVisible();

  // On a touch screen, a tap on the chart leaves its values on the screen.
  const phone = await browser.newContext({
    baseURL: info.project.use.baseURL,
    storageState: await page.context().storageState(),
    viewport: { width: 393, height: 852 },
    hasTouch: true,
  });
  const touched = await phone.newPage();
  await touched.goto("/fitness?tab=training&open=trends");
  await touched
    .getByRole("button", { name: /^Weight/ })
    .tap({ timeout: 15_000 });
  // Until the row has slid open, the next row covers the middle of the chart.
  const chart = touched.getByRole("img", { name: /three paths to 71\.7 kg$/ });
  await expect(
    chart.locator('xpath=ancestor::*[contains(@class, "MuiCollapse-root")][1]'),
  ).toHaveClass(/MuiCollapse-entered/);
  await chart.tap();
  await expect(touched.getByTestId("hover-readout")).toContainText("Expected");
  await phone.close();

  // Put the profile back as it was found.
  const cleared = await page.request.patch("/api/fitness/settings", {
    data: {
      weightPlanKgPerWeek: null,
      weightPlanStartedOn: null,
      goalWeightKg: null,
    },
  });
  expect(cleared.status()).toBe(204);
  await removeRun(page, name, iso(3));
});

// The height is a part of the profile form. The Body fat % goal page works a
// fat-free mass index from it, beside the male athletes'. The figures are
// invented: 80 kg at 24% body fat is 60.8 kg of lean mass, and 60.8 ÷ 1.815²
// is 18.5. The test clears the height before it ends.
test("a height saved on the profile works the FFMI beside the male athletes", async ({
  page,
}, info) => {
  const iso = (daysAgo: number) =>
    new Date(Date.now() - daysAgo * 86_400_000).toISOString().slice(0, 10);
  const name = `E2E height ${info.project.name}`;
  // Its own day, as the Lose It spec below has. A run left by a failed test on
  // the same day would count as already imported.
  await importRun(page, name, iso(5));
  const logged = await page.request.post("/api/fitness/body-metrics", {
    data: { date: iso(0), weightKg: 80, bodyFatPercent: 24 },
  });
  expect(logged.ok()).toBe(true);
  const emptied = await page.request.patch("/api/fitness/settings", {
    data: { heightCm: null },
  });
  expect(emptied.status()).toBe(204);

  const athletes = async () => {
    await page.goto("/fitness?tab=goals");
    const goal = page.getByRole("button", { name: "Body fat %", exact: true });
    await goal.click({ timeout: 15_000 });
    const detail = page.locator(`#${await goal.getAttribute("aria-controls")}`);
    await expect(
      page.locator(".MuiCollapse-entered").filter({ has: detail }),
    ).toBeVisible();
    await page
      .getByRole("button", { name: "You against male athletes", exact: true })
      .click();
    const table = page.getByRole("table", {
      name: "You against male athletes",
    });
    await expect(table).toBeVisible({ timeout: 15_000 });
    return table.getByRole("row").filter({ hasText: /^You now/ });
  };

  // With no height the row says so, and the page says where to set it.
  const before = await athletes();
  await expect(before.getByRole("cell").nth(3)).toHaveText("not set");
  await expect(before.getByRole("cell").nth(8)).toHaveText("");
  await expect(
    page.getByText("Set it on the Data tab, under Athlete profile"),
  ).toBeVisible();

  await page.goto("/fitness?tab=data&open=intake");
  const part = page.getByRole("region", { name: "Height", exact: true });
  await part.getByLabel("Height (cm)").fill("181.5");
  await part.getByRole("button", { name: "Save" }).click();
  await expect(part.getByRole("alert")).toContainText(
    "Saved the height. Nothing else changed.",
  );

  const after = await athletes();
  await expect(after.getByRole("cell").nth(3)).toHaveText("181.5");
  await expect(after.getByRole("cell").nth(7)).toHaveText("60.8");
  await expect(after.getByRole("cell").nth(8)).toHaveText("18.5");
  await expect(page.getByText("Height is 181.5 cm.")).toBeVisible();

  // Put the profile back as it was found.
  const cleared = await page.request.patch("/api/fitness/settings", {
    data: { heightCm: null },
  });
  expect(cleared.status()).toBe(204);
  await removeRun(page, name, iso(5));
});

// The profile's fields are a column on a phone. Until 2027-01-01 that column
// could wrap, so it took the width of its longest option: the record book menu
// ran 49 px past its part, and the card cut off its arrow.
test("every field of the athlete profile fits its part at phone widths", async ({
  page,
}, info) => {
  const day = new Date(Date.now() - 6 * 86_400_000).toISOString().slice(0, 10);
  const name = `E2E profile width ${info.project.name}`;
  await importRun(page, name, day);
  await page.goto("/fitness?tab=data&open=intake");
  const menu = page.getByRole("combobox", { name: "Grade targets against" });
  await expect(menu).toBeVisible({ timeout: 15_000 });
  const card = page.locator(".MuiCard-root").filter({ has: menu }).last();

  // Chromium can answer a measurement before the new width reaches its media
  // queries. Two drawn frames later it has.
  const resizeTo = async (width: number) => {
    await page.setViewportSize({ width, height: 874 });
    await page.evaluate(
      () =>
        new Promise((drawn) =>
          requestAnimationFrame(() => requestAnimationFrame(drawn)),
        ),
    );
  };

  for (const width of [402, 375, 320]) {
    await resizeTo(width);
    const fields = await card.locator("section").evaluateAll((parts) =>
      parts.flatMap((part) =>
        [
          ...part.querySelectorAll<HTMLElement>(".MuiInputBase-root, button"),
        ].map((field) => ({
          part: part.getAttribute("aria-label"),
          over: Math.round(
            field.getBoundingClientRect().right -
              part.getBoundingClientRect().right,
          ),
        })),
      ),
    );
    expect(fields.length).toBeGreaterThan(10);
    expect(
      fields.filter((f) => f.over > 0),
      `${width} px wide`,
    ).toEqual([]);
  }

  // The longest option stops before the arrow. Hiding the option's text
  // changes no pixel of the arrow. Nothing is saved.
  await resizeTo(402);
  await menu.click();
  await page.getByRole("option", { name: /^Unstated/ }).click();
  await expect(page.getByRole("listbox")).toHaveCount(0);
  await expect(menu).toHaveText(/^Unstated/);
  const arrow = card
    .getByRole("region", { name: "About you", exact: true })
    .locator(".MuiSelect-icon");
  const drawn = async (color: string) => {
    await menu.evaluate((el, c) => {
      el.style.color = c;
    }, color);
    return arrow.screenshot({ animations: "disabled" });
  };
  await expect
    .poll(async () => (await drawn("")).equals(await drawn("transparent")), {
      timeout: 5_000,
    })
    .toBe(true);

  await removeRun(page, name, day);
});

// The box posts Lose It's export, and the trends open on one Calories line.
// The figures are invented. The test clears the plan, the resting rate, and
// its run before it ends. The stored days mean nothing without a plan.
test("the calories line reads Lose It's days against the budget and a measured resting rate", async ({
  page,
}, info) => {
  const iso = (daysAgo: number) =>
    new Date(Date.now() - daysAgo * 86_400_000).toISOString().slice(0, 10);
  const slashed = (daysAgo: number) => {
    const [year, month, day] = iso(daysAgo).split("-");
    return `${month}/${day}/${year}`;
  };
  const name = `E2E calories ${info.project.name}`;

  // Its own day. A run left by a failed test on the same day would count as
  // already imported.
  await importRun(page, name, iso(4));

  // 1,900 eaten less 500 of exercise is 200 over the budget of 1,200.
  const posted = await page.request.post("/api/devbox/loseit", {
    headers: { Authorization: "Bearer development-heartbeat-token" },
    data: {
      profile: `Name,Value\nStart Date,${slashed(8)}\nGoal Weight,158`,
      dailyCalories: [
        "Date,Food cals,Exercise cals,Budget cals,EER",
        ...[8, 7, 6, 5, 4, 3, 2].map(
          (daysAgo) => `${slashed(daysAgo)},1900,500,1200,2200`,
        ),
      ].join("\n"),
    },
  });
  expect(posted.status(), await posted.text()).toBe(200);

  // The resting rate is a dated measurement, logged and kept.
  await page.goto("/fitness?tab=data&open=intake");
  const card = page.locator(".MuiCard-root").filter({
    has: page.getByRole("heading", { name: "Resting metabolic rate" }),
  });
  await card.getByLabel("Test date").fill(iso(8));
  await card.getByLabel("Resting rate (kcal a day)").fill("1,750");
  await card.getByRole("button", { name: "Save rate" }).click();
  await expect(card).toContainText(`${iso(8)}: 1,750 kcal a day, in use`);

  await page.goto("/fitness?tab=training&open=trends");
  const trends = page.getByRole("region", {
    name: "This week and your trends",
  });
  const row = trends.getByRole("button", { name: /^Calories/ });
  await expect(row).toContainText(
    "1,900 kcal a day eaten, 500 burned in exercise: 200 over the budget of 1,200",
    { timeout: 15_000 },
  );
  await row.click();
  await expect(trends).toContainText(
    `Averages of 7 logged days of 7, ${iso(8)} to ${iso(2)}.`,
  );
  await expect(trends).toContainText("Exercise calories are estimates.");

  // Put everything back as it was found.
  const cleared = await page.request.patch("/api/fitness/settings", {
    data: {
      weightPlanKgPerWeek: null,
      weightPlanStartedOn: null,
      goalWeightKg: null,
    },
  });
  expect(cleared.status()).toBe(204);
  await page.goto("/fitness?tab=data&open=intake");
  await card
    .getByRole("button", { name: `Remove the resting rate of ${iso(8)}` })
    .click();
  await expect(card).not.toContainText("1,750 kcal a day");

  await removeRun(page, name, iso(4));
});

// The pace calculator on the Calculators tab: one race in, its equivalents and the
// targets for a set of reps out, each with its arithmetic and sources. It
// saves nothing, so there is nothing to clean up.
test("the pace calculator turns a race into equivalents and rep targets, with its work shown", async ({
  page,
}) => {
  await page.goto("/fitness?tab=calculators&open=calculator");
  const card = page.getByRole("region", { name: "Pace calculator" });
  await expect(card).toBeVisible({ timeout: 15_000 });

  await card.getByRole("button", { name: "Marathon", exact: true }).click();
  await card.getByLabel("Race time").fill("2:50:00");
  await card.getByLabel("Rep distance").fill("800");
  await card.getByLabel("Reps").fill("8");
  await card.getByLabel("Weekly distance").fill("40 mi");
  await card.getByRole("button", { name: "Calculate" }).click();

  // 2:50:00 is VDOT 57.3. Its half marathon is 1:21:22 by Daniels and 1:21:32 by Riegel.
  await expect(card.getByText("VDOT 57.3", { exact: true })).toBeVisible();
  const table = card.getByRole("table", { name: "Paces" });
  const half = table.getByRole("row", { name: /Half marathon/ });
  await expect(half).toContainText("1:21:22");
  await expect(half).toContainText("1:21:32");
  await expect(table.getByRole("row", { name: /5 km/ })).toContainText("17:45");
  await expect(table.getByRole("row", { name: /400 m †/ })).toBeVisible();

  // 8 × 800 m: Interval pace fits, at 6.40 km over the 8% limit of 64.4 km (40 miles).
  const interval = card.getByRole("group", { name: "Interval pace (I)" });
  await expect(interval).toContainText(/each rep in 2:4\d to 2:5\d/);
  await expect(interval).toContainText(/Jog 1:5\d to 2:5\d/);
  await expect(interval).toContainText("6.40 km of a 5.15 km limit");
  await expect(interval).toContainText("Cut it to 6 reps");
  await expect(interval).toContainText("Trains aerobic power (VO2max)");
  await expect(
    card.getByText(/Trains speed and running economy/),
  ).toBeVisible();
  // An 800 m at Repetition pace runs past Daniels' 2 minutes.
  await expect(
    card.getByText(/Repetition pace \(R\): does not fit/),
  ).toBeVisible();

  // The arithmetic can be reworked by hand, and every source is named.
  await card.getByText("Arithmetic behind the equivalents").click();
  await expect(card.getByText("42195 m ÷ 170.00 min")).toBeVisible();
  await expect(card.getByText("248.2 m/min")).toBeVisible();
  await expect(card.getByText("Assumptions")).toBeVisible();
  await expect(
    card.getByRole("link", { name: /Running Intensities Built Into V\.O2/ }),
  ).toHaveAttribute(
    "href",
    "https://vdoto2.com/learn-more/training-definitions",
  );
  await expect(
    card.getByRole("link", { name: /An empirical study of race times/ }),
  ).toBeVisible();
});

/** The day this many days from today, as the browser's day reads. */
function dayFromToday(days: number): string {
  const day = new Date();
  day.setDate(day.getDate() + days);
  return day.toLocaleDateString("en-CA");
}

// Local compose reads a made-up calendar (IntervalsIcu__Fake in
// compose.yaml). A test that needs its own runs stubs the plan with these.
// The runs are invented, in the calendar's shape: each speed names its
// treadmill incline, and a quality session is named Q1 to Q3.
function invented(
  date: string,
  minutes: number,
  steps = ["Easy, incline 1", "Easy, incline 1"],
  kind = "E day",
) {
  const pace = { kmhLow: 8, kmhHigh: 9, paceFast: 400, paceSlow: 450 };
  return {
    date,
    kind,
    minutes,
    kilometers: 7,
    sets: [10, minutes - 10].map((part, i) => ({
      times: 1,
      steps: [
        {
          text: steps[i],
          seconds: part * 60,
          meters: null,
          intensity: null,
          zone: "E",
          unknown: false,
          ...pace,
        },
      ],
    })),
  };
}

/** Removes every logged LT pace, so a run starts from none whatever an
 *  earlier run left in the database. */
async function clearLtPace(page: Page) {
  const held = await page.request.get("/api/fitness/thresholds");
  expect(held.ok()).toBe(true);
  for (const entry of (await held.json()) as { id: string; kind: string }[]) {
    if (entry.kind !== "lt-pace") continue;
    const gone = await page.request.delete(
      `/api/fitness/thresholds/${entry.id}`,
    );
    expect(gone.ok()).toBe(true);
  }
}

test("the Training tab opens on today's run and the week, with no taps", async ({
  page,
}) => {
  await clearLtPace(page);
  await page.route("**/api/fitness/plan*", (route) =>
    route.fulfill({
      json: {
        configured: true,
        runs: [
          invented(dayFromToday(0), 50),
          invented(dayFromToday(7), 65),
          invented(
            dayFromToday(7),
            20,
            ["Run 200 in 54 s, incline 1", "Run 600 in 162 s, incline 1"],
            "Q2 Repetitions",
          ),
        ],
      },
    }),
  );
  await page.goto("/fitness?tab=training");
  const plan = page.getByRole("region", { name: "Daniels plan" });
  const today = plan.getByRole("region", { name: "Today's run" });
  await expect(today).toContainText("Today, ", { timeout: 15_000 });
  await expect(today).toContainText("50 min");
  // A step's speed and pace both read faster end first.
  await expect(today).toContainText("9.0 to 8.0 km/h");
  await expect(today).toContainText("About 7 km");
  // Each treadmill speed says its incline, and the pace is the road's.
  await expect(today).toContainText("Easy, treadmill at 1% incline");
  await expect(today).toContainText("6:40 to 7:30/km on road or track");
  await expect(today).not.toContainText("incline 1");

  // The plan sits in the section box the section under it has, and is open.
  const header = page.locator("#part-training-daniels-header");
  await expect(header).toHaveAttribute("aria-expanded", "true");
  const frames = await page
    .locator("#part-training-daniels-header, #part-training-trends-header")
    .evaluateAll((headers) =>
      headers.map((h) => {
        const box = h.closest(".MuiAccordion-root") as HTMLElement;
        const { left, width } = box.getBoundingClientRect();
        const { borderLeftWidth, borderLeftColor, backgroundColor } =
          getComputedStyle(box);
        return [
          Math.round(left),
          Math.round(width),
          borderLeftWidth,
          borderLeftColor,
          backgroundColor,
        ].join(" ");
      }),
    );
  expect(frames).toHaveLength(2);
  expect(frames[0]).toBe(frames[1]);
  expect(frames[0]).toMatch(/ 1px /);

  // His Daniels paces, Mod included, show with no taps, and fit a phone's
  // width. No LT pace is logged here, so the table has no LT row.
  const paces = plan.getByRole("table", { name: "Your training paces" });
  await expect(paces.getByRole("rowheader")).toHaveText([
    "E Easy",
    "Mod Moderate",
    "M Marathon",
    "T Threshold",
    "I Interval",
    "R Repetition",
  ]);
  await expect(paces.getByRole("row").nth(1)).toContainText(
    /\d:\d\d to \d:\d\d\d{1,2}\.\d to \d{1,2}\.\d/,
  );
  await expect(paces.getByRole("columnheader").nth(2)).toHaveText(
    /^Treadmill at \d{1,2}(\.\d)?% incline, km\/h$/,
  );
  // Each band reads faster end first in both columns: the lower min per km
  // sits beside the higher km/h. Daniels prints a band that way (Daniels'
  // Running Formula, 4th edition, Table 5.2, page 80).
  const bands = await paces
    .getByRole("row")
    .evaluateAll((rows) =>
      rows
        .slice(1)
        .map((row) =>
          [...row.querySelectorAll("td")].map((cell) => cell.textContent ?? ""),
        ),
    );
  expect(bands).toHaveLength(6);
  for (const [pace, speed] of bands) {
    const [first, second] = pace.split(" to ").map((clock) => {
      const [min, sec] = clock.split(":").map(Number);
      return min * 60 + sec;
    });
    const [kmhFirst, kmhSecond] = speed.split(" to ").map(Number);
    expect(first, pace).toBeLessThan(second);
    expect(kmhFirst, speed).toBeGreaterThan(kmhSecond);
  }
  const desktop = page.viewportSize();
  await page.setViewportSize({ width: 375, height: 812 });
  const fit = await paces.evaluate((table) => {
    const card = table.closest(".MuiCardContent-root") as HTMLElement;
    const style = getComputedStyle(card);
    const inner =
      card.getBoundingClientRect().right -
      Number.parseFloat(style.paddingRight);
    return table.getBoundingClientRect().right - inner;
  });
  expect(fit).toBeLessThanOrEqual(0.5);
  if (desktop) await page.setViewportSize(desktop);

  const week = plan.getByRole("region", { name: "The week" });
  await expect(week).toContainText("Week 1 of 2");
  // A day with no run is an E day with Daniels' rule, never "Rest".
  await expect(week.getByText("Rest")).toHaveCount(0);
  await expect(
    week.getByText("No run needed, or 30 min or more at 9.0 to 8.0 km/h"),
  ).toHaveCount(6);
  await expect(week).toContainText(
    "Treadmill km/h is at 1% incline. Min per km is for road or track.",
  );
  await week.getByRole("button", { name: /50 min E day/ }).click();
  await expect(week.getByRole("list", { name: "Steps" })).toBeVisible();

  await week.getByRole("button", { name: "Week after" }).click();
  await expect(week).toContainText("Week 2 of 2");
  await expect(week).toContainText("1 h 25 min");
  // A quality day carries Daniels' label.
  await expect(week).toContainText("20 min Q2 Repetitions");
  await expect(week).toContainText(
    /Quality days: Q2 (Sun|Mon|Tue|Wed|Thu|Fri|Sat)\./,
  );
  await week.getByRole("button", { name: /^Back to/ }).click();
  await expect(week).toContainText("Week 1 of 2");

  await plan.getByRole("button", { name: "How the mileage climbs" }).click();
  await expect(
    plan.getByRole("table", { name: "How the mileage climbs" }),
  ).toBeVisible();
  await plan.getByRole("button", { name: "Paces on the calendar" }).click();
  await expect(
    plan.getByRole("table", { name: "Paces from today on" }),
  ).toContainText("9.0 to 8.06:40 to 7:30");
  await plan
    .getByRole("button", { name: "Rules, sources, and arithmetic" })
    .click();
  // The worked example uses the fast end of Easy in the pace table, and its
  // arithmetic holds.
  const worked = plan.getByText(/3,600 ÷ \d+ ÷ 1\.045 = \d+\.\d km\/h/);
  await expect(worked).toBeVisible();
  const [, seconds, kmh] =
    /3,600 ÷ (\d+) ÷ 1\.045 = (\d+\.\d) km\/h/.exec(
      (await worked.textContent()) ?? "",
    ) ?? [];
  expect((3600 / Number(seconds) / 1.045).toFixed(1)).toBe(kmh);
  await expect(
    plan
      .getByRole("table", { name: "Your training paces" })
      .getByRole("row", { name: /^E Easy/ }),
  ).toContainText(`${kmh} to `);
  await expect(plan.getByText(/Q1, Q2, and Q3/)).toBeVisible();

  // A day that opens lines up with a rest day.
  const lefts = await week
    .getByText(/^(Sun|Mon|Tue|Wed|Thu|Fri|Sat) \d/)
    .evaluateAll((days) => days.map((d) => d.getBoundingClientRect().left));
  expect(lefts).toHaveLength(7);
  expect(Math.max(...lefts) - Math.min(...lefts)).toBeLessThanOrEqual(0.5);

  // Nothing runs past the side of the screen, at a phone's width too.
  await page.setViewportSize({ width: 375, height: 812 });
  expect(
    await page.evaluate(
      () => document.documentElement.scrollWidth - window.innerWidth,
    ),
  ).toBeLessThanOrEqual(0);
  // Each value in the tables stays on one line there.
  const heights = await plan
    .getByRole("table")
    .locator("tbody tr")
    .evaluateAll((rows) => rows.map((r) => r.getBoundingClientRect().height));
  expect(heights.length).toBeGreaterThan(0);
  expect(Math.max(...heights)).toBeLessThan(45);
  // The card clips a table that is too wide, so the page's width cannot show it.
  const spill = await plan.getByRole("table").evaluateAll((tables) =>
    tables.map((t) => {
      const box = t.parentElement;
      return box === null ? 1 : t.scrollWidth - box.clientWidth;
    }),
  );
  expect(Math.max(...spill)).toBeLessThanOrEqual(0);
});

// Neb, 2026-12-31: "add the MOD pace that is mentioned to abera.tech on the
// plan and calculator portions, and add my lactate threshold pace also". The
// LT pace is logged where he logs it, on the Thresholds card, and read on both
// tabs. The test removes its entry, and one a stopped run left behind.
// His real page holds eleven marks of his own: six paces, the LT pace, an
// aerobic test, and three efforts. The test database holds six, so the rest
// are added to the summary on its way to the page. One effort carries the
// longest name on his page.
async function elevenOwnMarks(page: Page) {
  await page.route("**/api/fitness/summary", async (route) => {
    const response = await route.fetch();
    const summary = await response.json();
    summary.settings.ltSecondsPerKm = 340;
    summary.fieldTests = [
      {
        kind: "aet",
        activityId: "e2e-aet",
        date: "2026-05-11",
        secPerKm: 440,
        averageHr: 146,
        driftPercent: 2,
        indoor: true,
        evidence: "",
      },
    ];
    summary.efforts = [300, 310, 313].map((secPerKm, i) => ({
      id: null,
      kind: "Race",
      date: `2026-1${i}-05`,
      name:
        i === 2
          ? "5 mile time trial, Hinds Point certified course"
          : `E2E effort ${i}`,
      distanceMeters: 5000,
      seconds: secPerKm * 5,
      altitudeMeters: 0,
      vdot: 40,
      isAnchor: i === 0,
      removable: false,
      note: null,
    }));
    await route.fulfill({ response, json: summary });
  });
}

// Draws the page in one named font. A style sheet made in script passes the
// content security policy, and it is in place before the scale measures its
// letters.
async function drawnIn(page: Page, family: string) {
  await page.addInitScript((name) => {
    const sheet = new CSSStyleSheet();
    sheet.replaceSync(`* { font-family: "${name}" !important; }`);
    document.adoptedStyleSheets = [sheet];
  }, family);
}

// What the scale draws, measured on the page in screen pixels.
function scaleGeometry(scale: Locator) {
  return scale.evaluate((svg) => {
    const view = document.documentElement.clientWidth;
    const frame = svg.getBoundingClientRect();
    const zoom = (svg as SVGSVGElement).getScreenCTM()?.a ?? 1;
    const inView = (box: DOMRect) =>
      box.left >= -0.5 &&
      box.right <= view + 0.5 &&
      box.left >= frame.left - 0.5 &&
      box.right <= frame.right + 0.5 &&
      box.top >= frame.top - 0.5 &&
      box.bottom <= frame.bottom + 0.5;
    // The letters' own box, on the screen, from the text's own measure.
    const letters = (text: SVGTextElement) => {
      const box = text.getBBox();
      const onScreen = text.getScreenCTM();
      if (!onScreen) return text.getBoundingClientRect();
      return new DOMRect(
        onScreen.a * box.x + onScreen.e,
        onScreen.d * box.y + onScreen.f,
        onScreen.a * box.width,
        onScreen.d * box.height,
      );
    };
    const texts = [...svg.querySelectorAll("text")].map((text) => ({
      words: text.textContent ?? "",
      box: letters(text),
      px: Number.parseFloat(getComputedStyle(text).fontSize) * zoom,
      tick: text.getAttribute("data-tick"),
    }));
    // A word's box is its line box, taller than its letters, so two lines
    // of one label share a few pixels of it.
    const overlaps: string[] = [];
    for (let i = 0; i < texts.length; i++) {
      for (let j = i + 1; j < texts.length; j++) {
        const a = texts[i].box;
        const b = texts[j].box;
        if (
          Math.min(a.right, b.right) - Math.max(a.left, b.left) > 1 &&
          Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top) > 3
        ) {
          overlaps.push(`${texts[i].words} | ${texts[j].words}`);
        }
      }
    }
    const scrollsSideways: string[] = [];
    for (let el = svg.parentElement; el; el = el.parentElement) {
      if (el.scrollWidth - el.clientWidth > 1) {
        scrollsSideways.push(
          `${el.tagName.toLowerCase()} ${el.getAttribute("aria-label") ?? ""}`.trim(),
        );
      }
    }
    const rails = [...svg.querySelectorAll("[data-rail]")].map((rail) =>
      rail.getBoundingClientRect(),
    );
    const ticksInView: Record<string, number> = {};
    for (const text of texts) {
      if (text.tick !== null && inView(text.box)) {
        ticksInView[text.tick] = (ticksInView[text.tick] ?? 0) + 1;
      }
    }
    return {
      railsInView: rails.filter(inView).length,
      ticksInView,
      wordsPastTheEdge: texts.filter((t) => !inView(t.box)).map((t) => t.words),
      smallestTextPx: Math.round(Math.min(...texts.map((t) => t.px)) * 10) / 10,
      overlaps,
      scrollsSideways,
    };
  });
}

// The marks the scale draws, top to bottom, with the words drawn for each.
// A label wraps at " · " on a narrow screen, so the dots are left out of
// the comparison.
function drawnMarks(scale: Locator) {
  return scale.evaluate((svg) => ({
    marks: [...svg.querySelectorAll("[data-mark]")].map((mark) => ({
      kind: mark.getAttribute("data-mark"),
      title: mark.getAttribute("data-title"),
      words: [...mark.querySelectorAll("text")]
        .map((text) => text.textContent ?? "")
        .join(" ")
        .replaceAll("·", " ")
        .replace(/\s+/g, " ")
        .trim(),
      // The label's top. The mark's own box takes in its dot on the rail.
      top: mark.querySelector("text")?.getBoundingClientRect().top ?? 0,
    })),
    ticks: [...svg.querySelectorAll("text[data-tick]")].map(
      (text) => `${text.getAttribute("data-tick")} ${text.textContent}`,
    ),
  }));
}

// On 2026-12-31 the scale opened on his iPhone with its rail and every tick
// number past the right edge, 341 px of it out of view, and its smallest
// words 7.8 px tall. The scale is now one column that fits the screen.
test("the Pace scale opens whole on a 393 px phone, with eleven marks of his own", async ({
  page,
}) => {
  await elevenOwnMarks(page);
  await page.setViewportSize({ width: 393, height: 852 });
  await page.goto("/fitness?tab=calculators&open=scale");
  const scale = page.locator('svg[aria-label^="Running pace scale"]');
  // A label wraps on a phone, so each is found by its first word.
  await expect(
    scale.locator("text", { hasText: "Lactate" }).first(),
  ).toBeVisible({ timeout: 15_000 });
  await expect(
    scale.locator("text", { hasText: "Hinds" }).first(),
  ).toBeVisible();

  expect(await scaleGeometry(scale)).toEqual({
    railsInView: 2,
    ticksInView: { "min/km": 12, "km/h": 12, "min/mile": 13 },
    wordsPastTheEdge: [],
    smallestTextPx: 11,
    overlaps: [],
    scrollsSideways: [],
  });
  const pageOver = await page.evaluate(
    () => document.documentElement.scrollWidth - window.innerWidth,
  );
  expect(pageOver).toBeLessThanOrEqual(0);
  // The drawing that scrolled sideways is gone, and so is its name.
  await expect(
    page.getByRole("region", { name: /scrolls sideways/i }),
  ).toHaveCount(0);
});

// On 2026-12-31 his iPhone showed the colored leader lines running through
// 3:30, 4:00, 4:30, 7:00, 8:00, 12:00, and 15:00 in the min/mile column. A
// leader has to cross that column to reach its label, so each number sits
// on a plate in the page color. The first plates were 22 px tall, and on
// his iPhone they cut the steep leaders between 12:00 and 18:00 into pieces
// too short to follow. A plate now clears the digits by 2 px. The proof is
// in pixels, from pictures of the drawing with and without its leaders,
// its plates, and everything else.
test("no leader line touches a pace per mile number on the Pace scale, and the plates hide a tenth of the leaders", async ({
  page,
}) => {
  await elevenOwnMarks(page);
  await page.setViewportSize({ width: 393, height: 852 });
  for (const mode of ["light", "dark"] as const) {
    await page.addInitScript((m) => localStorage.setItem("mui-mode", m), mode);
    await page.goto("/fitness?tab=calculators&open=scale");
    await expect(page.locator("html")).toHaveAttribute(
      "data-mui-color-scheme",
      mode,
    );
    const scale = page.locator('svg[aria-label^="Running pace scale"]');
    await expect(
      scale.locator("text", { hasText: "Hinds" }).first(),
    ).toBeVisible({ timeout: 15_000 });

    const boxes = await scale.evaluate((svg) => {
      // Each box in CSS pixels from the drawing's own corner, a pixel wider
      // on every side. The pictures below are of the drawing alone.
      const zoom = (svg as SVGSVGElement).getScreenCTM()?.a ?? 1;
      const onPicture = (box: {
        x: number;
        y: number;
        width: number;
        height: number;
      }) => ({
        left: Math.floor(zoom * box.x) - 1,
        top: Math.floor(zoom * box.y) - 1,
        right: Math.ceil(zoom * (box.x + box.width)) + 1,
        bottom: Math.ceil(zoom * (box.y + box.height)) + 1,
      });
      const view = (svg as SVGSVGElement).viewBox.baseVal;
      // A leader runs level, slants across the column, and runs level again.
      const slant = (
        svg.querySelector("polyline")?.getAttribute("points") ?? ""
      )
        .split(" ")
        .map((point) => Number(point.split(",")[0]));
      return {
        width: svg.getBoundingClientRect().width,
        frame: onPicture(view),
        // The part of the drawing the leaders slant across, top to bottom.
        column: onPicture({
          x: slant[1],
          y: view.y,
          width: slant[2] - slant[1],
          height: view.height,
        }),
        ticks: [
          ...svg.querySelectorAll<SVGTextElement>('[data-tick="min/mile"]'),
        ].map((text) => ({
          words: text.textContent ?? "",
          ...onPicture(text.getBBox()),
        })),
      };
    });
    expect(boxes.ticks).toHaveLength(13);
    expect(boxes.column.right - boxes.column.left).toBeGreaterThan(30);

    const shot = async () =>
      (await scale.screenshot({ animations: "disabled" })).toString("base64");
    const style = (selector: string, property: string, value: string) =>
      scale.evaluate(
        (svg, [chosen, name, to]) => {
          for (const el of svg.querySelectorAll<SVGElement>(chosen)) {
            el.style.setProperty(name, to);
          }
        },
        [selector, property, value],
      );
    const drawn = await shot();
    await style("polyline", "visibility", "hidden");
    const noLeaders = await shot();
    await style("[data-plate]", "visibility", "hidden");
    const noPlates = await shot();
    // Every other part of the drawing goes, so nothing stands over a leader.
    await style("*:not(polyline):not(g)", "visibility", "hidden");
    const blank = await shot();
    await style("polyline", "visibility", "visible");
    const leadersOnly = await shot();

    const seen = await page.evaluate(
      async ({ shots, boxes }) => {
        const pixels = async (base64: string) => {
          const bytes = Uint8Array.from(atob(base64), (ch) => ch.charCodeAt(0));
          const picture = await createImageBitmap(
            new Blob([bytes], { type: "image/png" }),
          );
          const canvas = document.createElement("canvas");
          canvas.width = picture.width;
          canvas.height = picture.height;
          const context = canvas.getContext("2d", {
            willReadFrequently: true,
          });
          if (!context) throw new Error("no 2d canvas");
          context.drawImage(picture, 0, 0);
          return {
            data: context.getImageData(0, 0, picture.width, picture.height)
              .data,
            width: picture.width,
            height: picture.height,
          };
        };
        type Picture = Awaited<ReturnType<typeof pixels>>;
        const p: Record<string, Picture> = {};
        for (const [name, base64] of Object.entries(shots)) {
          p[name] = await pixels(base64);
        }
        // A picture may be drawn at more than one pixel to the CSS pixel.
        const zoom = p.drawn.width / boxes.width;
        type Box = { left: number; top: number; right: number; bottom: number };
        const scaled = (box: Box) => ({
          x0: Math.max(0, Math.round(box.left * zoom)),
          y0: Math.max(0, Math.round(box.top * zoom)),
          x1: Math.min(p.drawn.width, Math.round(box.right * zoom)),
          y1: Math.min(p.drawn.height, Math.round(box.bottom * zoom)),
        });
        // How far one pixel's color is from the same pixel of another picture.
        const apart = (a: Picture, b: Picture, x: number, y: number) => {
          const i = (y * a.width + x) * 4;
          return (
            Math.abs(a.data[i] - b.data[i]) +
            Math.abs(a.data[i + 1] - b.data[i + 1]) +
            Math.abs(a.data[i + 2] - b.data[i + 2])
          );
        };
        const count = (a: Picture, b: Picture, box: Box) => {
          const { x0, y0, x1, y1 } = scaled(box);
          let changed = 0;
          for (let y = y0; y < y1; y++) {
            for (let x = x0; x < x1; x++) {
              if (apart(a, b, x, y) > 12) changed++;
            }
          }
          return changed;
        };
        // A digit's own pixels, and how many of them have a pixel of a
        // leader on them or within one CSS pixel of them. A pixel counts
        // as a digit's or a leader's when it is plainly drawn, past the
        // faint edge that smoothing leaves.
        const reach = Math.max(1, Math.round(zoom));
        const touched = boxes.ticks.map((tick) => {
          const { x0, y0, x1, y1 } = scaled(tick);
          let digits = 0;
          let met = 0;
          for (let y = y0; y < y1; y++) {
            for (let x = x0; x < x1; x++) {
              if (apart(p.noLeaders, p.blank, x, y) <= 90) continue;
              digits++;
              let near = false;
              for (let dy = -reach; dy <= reach && !near; dy++) {
                for (let dx = -reach; dx <= reach && !near; dx++) {
                  const nx = x + dx;
                  const ny = y + dy;
                  if (
                    nx >= 0 &&
                    ny >= 0 &&
                    nx < p.drawn.width &&
                    ny < p.drawn.height &&
                    apart(p.drawn, p.noLeaders, nx, ny) > 90
                  ) {
                    near = true;
                  }
                }
              }
              if (near) met++;
            }
          }
          return { words: tick.words, digits, met };
        });
        return {
          leaders: count(p.drawn, p.noLeaders, boxes.frame),
          plates: count(p.noLeaders, p.noPlates, boxes.frame),
          shown: count(p.drawn, p.noLeaders, boxes.column),
          whole: count(p.leadersOnly, p.blank, boxes.column),
          numbersDrawn: touched.filter((tick) => tick.digits > 20).length,
          touched: touched.filter((tick) => tick.met > 0),
        };
      },
      { shots: { drawn, noLeaders, noPlates, blank, leadersOnly }, boxes },
    );

    // The leaders are drawn: taking them away changes the picture.
    expect(seen.leaders, mode).toBeGreaterThan(500);
    // Every number is found in the picture, and no leader touches a digit.
    expect(seen.numbersDrawn, mode).toBe(13);
    expect(seen.touched, mode).toEqual([]);
    // A plate is the color of the page and covers nothing but leaders: with
    // the leaders gone, taking the plates away changes no pixel.
    expect(seen.plates, mode).toBe(0);
    // Where the leaders slant across the column, 0.90 of their pixels show
    // on each engine. Under the 22 px plates 0.80 showed.
    expect(seen.whole, mode).toBeGreaterThan(500);
    expect(seen.shown / seen.whole, mode).toBeGreaterThanOrEqual(0.88);
  }
});

// The scale wraps a label by the letters the device draws. On 2026-12-31 his
// iPhone drew the 5 mile label on four lines where this suite's browsers
// drew three, and the first build split a date there that no browser here
// split. So the scale is drawn in two more fonts. Liberation Sans has
// Arial's widths and wraps his labels as his iPhone does, and every check
// runs in it. Liberation Mono is wider than any phone's letters. The tick
// columns are sized for a proportional font's digits, so in Mono the checks
// are the labels' own: whole dates, no overlap, and no line past the edge.
for (const family of ["Liberation Sans", "Liberation Mono"]) {
  test(`the Pace scale holds on a 393 px phone drawn in ${family}`, async ({
    page,
  }) => {
    await elevenOwnMarks(page);
    await drawnIn(page, family);
    await page.setViewportSize({ width: 393, height: 852 });
    await page.goto("/fitness?tab=calculators&open=scale");
    const scale = page.locator('svg[aria-label^="Running pace scale"]');
    await expect(
      scale.locator("text", { hasText: "Hinds" }).first(),
    ).toBeVisible({ timeout: 15_000 });
    // The page is drawn in the font asked for.
    expect(
      await scale.evaluate((svg) =>
        getComputedStyle(svg.querySelector("text") ?? svg)
          .fontFamily.replaceAll('"', "")
          .replaceAll("'", ""),
      ),
    ).toBe(family);
    const geometry = await scaleGeometry(scale);
    if (family === "Liberation Sans") {
      expect(geometry).toEqual({
        railsInView: 2,
        ticksInView: { "min/km": 12, "km/h": 12, "min/mile": 13 },
        wordsPastTheEdge: [],
        smallestTextPx: 11,
        overlaps: [],
        scrollsSideways: [],
      });
    }
    expect(geometry.overlaps).toEqual([]);
    expect(geometry.scrollsSideways).toEqual([]);
    const labels = await scale.evaluate((svg) => {
      const edge = (svg as SVGSVGElement).viewBox.baseVal.width;
      return [...svg.querySelectorAll("[data-mark]")].map((mark) => {
        const lines = [...mark.querySelectorAll("text")];
        return {
          title: mark.getAttribute("data-title") ?? "",
          lines: lines.map((text) => text.textContent ?? ""),
          pastTheEdge: lines
            .filter((text) => {
              const box = text.getBBox();
              return box.x < 0 || box.x + box.width > edge + 0.5;
            })
            .map((text) => text.textContent ?? ""),
        };
      });
    });
    expect(labels).toHaveLength(24);
    expect(labels.flatMap((label) => label.pastTheEdge)).toEqual([]);
    // No date is split across two lines: none ends at its month or its day.
    expect(
      labels
        .map((label) => label.lines.join("\n"))
        .filter((text) =>
          /[A-Z][a-z]{2}\n\d{1,2}, \d{4}|[A-Z][a-z]{2} \d{1,2},\n\d{4}/.test(
            text,
          ),
        ),
    ).toEqual([]);
    if (family === "Liberation Sans") {
      // The four lines his iPhone drew: three of the title, one of the pace.
      const fiveMile = labels.find((label) => label.title.startsWith("5 mile"));
      expect(fiveMile?.lines.slice(0, 3)).toEqual([
        "5 mile time trial, Hinds",
        "Point certified course,",
        "Dec 5, 2026",
      ]);
      expect(fiveMile?.lines).toHaveLength(4);
    }
  });
}

// Neb chose on 2026-12-31, for the Training and Calculators tabs, that a
// band reads faster end first, as Daniels prints it. The scale wrote the
// slower end first.
test("a band on the Pace scale reads faster end first", async ({ page }) => {
  await elevenOwnMarks(page);
  await page.setViewportSize({ width: 393, height: 852 });
  await page.goto("/fitness?tab=calculators&open=scale");
  const scale = page.locator('svg[aria-label^="Running pace scale"]');
  await expect(scale.locator("text", { hasText: "Hinds" }).first()).toBeVisible(
    { timeout: 15_000 },
  );
  const words = await scale.evaluate((svg) =>
    [...svg.querySelectorAll("[data-mark]")].map((mark) =>
      [...mark.querySelectorAll("text")]
        .map((text) => text.textContent ?? "")
        .join(" "),
    ),
  );
  const bands = words.flatMap((label) =>
    [...label.matchAll(/(\d+):(\d\d) to (\d+):(\d\d) \/(km|mi)/g)].map(
      (found) => ({
        label,
        first: Number(found[1]) * 60 + Number(found[2]),
        second: Number(found[3]) * 60 + Number(found[4]),
      }),
    ),
  );
  // His paces hold a band, and it is written per km and per mile.
  expect(bands.length).toBeGreaterThanOrEqual(2);
  expect(bands.filter((band) => band.first >= band.second)).toEqual([]);
});

// On his iPhone "km/h" sat a line below "min/km" and "min/mile".
test("the Pace scale's three column titles share one line, each over its numbers", async ({
  page,
}) => {
  await page.setViewportSize({ width: 393, height: 852 });
  await page.goto("/fitness?tab=calculators&open=scale");
  const scale = page.locator('svg[aria-label^="Running pace scale"]');
  await expect(scale.getByText("Easy pace").first()).toBeVisible({
    timeout: 15_000,
  });
  const titles = await scale.evaluate((svg) => {
    const letters = (text: SVGTextElement) => {
      const box = text.getBBox();
      const m = text.getScreenCTM() ?? new DOMMatrix();
      return {
        left: m.a * box.x + m.e,
        right: m.a * (box.x + box.width) + m.e,
        bottom: m.d * (box.y + box.height) + m.f,
      };
    };
    const texts = [...svg.querySelectorAll<SVGTextElement>("text")];
    return ["km/h", "min/km", "min/mile"].map((unit) => {
      const title = texts.find(
        (text) => !text.dataset.tick && text.textContent === unit,
      );
      const numbers = texts
        .filter((text) => text.dataset.tick === unit)
        .map(letters);
      const box = title ? letters(title) : null;
      return {
        unit,
        ...box,
        // The share of the column's numbers the title stands over.
        overNumbers:
          box === null
            ? 0
            : numbers.filter(
                (n) =>
                  Math.min(n.right, box.right) > Math.max(n.left, box.left),
              ).length / numbers.length,
      };
    });
  });
  expect(titles.map((title) => title.overNumbers)).toEqual([1, 1, 1]);
  const bottoms = titles.map((title) => title.bottom ?? 0);
  expect(Math.max(...bottoms) - Math.min(...bottoms)).toBeLessThanOrEqual(0.5);
  // Left to right, with room between them.
  for (let i = 1; i < titles.length; i++) {
    expect(
      (titles[i].left ?? 0) - (titles[i - 1].right ?? 0),
      `${titles[i - 1].unit} | ${titles[i].unit}`,
    ).toBeGreaterThanOrEqual(4);
  }
});

// His iPhone 17 Pro turned sideways is 852 by 393. iPhone Mirroring cannot
// turn the phone, so this width is proven here.
test("the Pace scale fits a phone turned sideways, 852 px wide", async ({
  page,
}) => {
  await elevenOwnMarks(page);
  await page.setViewportSize({ width: 852, height: 393 });
  await page.goto("/fitness?tab=calculators&open=scale");
  const scale = page.locator('svg[aria-label^="Running pace scale"]');
  await expect(scale.locator("text", { hasText: "Hinds" }).first()).toBeVisible(
    { timeout: 15_000 },
  );
  expect(await scaleGeometry(scale)).toEqual({
    railsInView: 2,
    ticksInView: { "min/km": 12, "km/h": 12, "min/mile": 13 },
    wordsPastTheEdge: [],
    smallestTextPx: 11,
    overlaps: [],
    scrollsSideways: [],
  });
  expect(
    await page.evaluate(
      () => document.documentElement.scrollWidth - window.innerWidth,
    ),
  ).toBeLessThanOrEqual(0);
  // The date at the end of a label is never split across two lines.
  const lines = await scale.evaluate((svg) =>
    [...svg.querySelectorAll("[data-mark] text")].map(
      (text) => text.textContent ?? "",
    ),
  );
  expect(lines.filter((line) => /^\d{1,2}, \d{4}$|^\d{4}$/.test(line))).toEqual(
    [],
  );
});

// The rail is where a finger reads an exact speed. On a phone it sits 44 px
// from the left edge of the drawing, so the value has to open inside it.
test("a finger on the Pace scale's rail reads the speed and both paces", async ({
  page,
  browser,
}, info) => {
  const phone = await browser.newContext({
    baseURL: info.project.use.baseURL,
    storageState: await page.context().storageState(),
    viewport: { width: 393, height: 852 },
    hasTouch: true,
  });
  const touched = await phone.newPage();
  await touched.goto("/fitness?tab=calculators&open=scale");
  const scale = touched.locator('svg[aria-label^="Running pace scale"]');
  const tick = scale.locator('[data-tick="min/km"]', { hasText: /^5:00$/ });
  await tick.scrollIntoViewIfNeeded({ timeout: 15_000 });
  const at = await scale.evaluate((svg) => {
    const box = (el: Element | null) => el?.getBoundingClientRect();
    const rail = box(svg.querySelector("[data-rail]"));
    const tick = box(
      [...svg.querySelectorAll('[data-tick="min/km"]')].find(
        (el) => el.textContent === "5:00",
      ) ?? null,
    );
    if (!rail || !tick) return null;
    return { x: rail.left + rail.width / 2, y: tick.top + tick.height / 2 };
  });
  expect(at).not.toBeNull();
  if (!at) return;
  await touched.touchscreen.tap(at.x, at.y);
  const readout = touched.getByTestId("hover-readout");
  // 5:00 a kilometer is 12 km/h, 7.5 mph, and 8:03 a mile.
  await expect(readout).toContainText("12 km/h (7.5 mph)");
  await expect(readout).toContainText("5:00 /km · 8:03 /mi");
  const inside = await scale.evaluate((svg) => {
    const frame = svg.getBoundingClientRect();
    const box = svg
      .querySelector('[data-testid="hover-readout"] rect')
      ?.getBoundingClientRect();
    return (
      box !== undefined &&
      box.left >= frame.left &&
      box.right <= frame.right &&
      box.top >= frame.top &&
      box.bottom <= frame.bottom
    );
  });
  expect(inside).toBe(true);
  await phone.close();
});

// Neb, 2026-12-31: "I don't want to maintain two images." A chart is one
// drawing on every device.
test("the Pace scale draws the same marks in the same order on a phone and on a desktop", async ({
  page,
}) => {
  await elevenOwnMarks(page);
  const drawn = [];
  for (const viewport of [
    { width: 393, height: 852 },
    { width: 1280, height: 800 },
  ]) {
    await page.setViewportSize(viewport);
    await page.goto("/fitness?tab=calculators&open=scale");
    const scale = page.locator('svg[aria-label^="Running pace scale"]');
    await expect(
      scale.locator("text", { hasText: "Lactate" }).first(),
    ).toBeVisible({ timeout: 15_000 });
    const found = await drawnMarks(scale);
    // Three road speeds, nine records, the treadmill, and eleven of his own.
    expect(found.marks).toHaveLength(24);
    expect(found.ticks).toHaveLength(37);
    const tops = found.marks.map((mark) => mark.top);
    expect(tops).toEqual([...tops].sort((a, b) => a - b));
    const geometry = await scaleGeometry(scale);
    expect(geometry.wordsPastTheEdge).toEqual([]);
    expect(geometry.overlaps).toEqual([]);
    expect(geometry.smallestTextPx).toBe(11);
    drawn.push({
      marks: found.marks.map(({ kind, title, words }) => ({
        kind,
        title,
        words,
      })),
      ticks: found.ticks,
    });
  }
  expect(drawn[0]).toEqual(drawn[1]);
});

// On 2026-12-31 the live page drew the scale's words white on the light page.
// The scale read its colors from the theme object, which holds the scheme the
// site opens in, so a visitor who picked light got the dark scheme's ink.
test("the words on the Pace scale stand out from the page in light and in dark", async ({
  page,
}) => {
  for (const mode of ["light", "dark"] as const) {
    // MUI keeps the choice in localStorage. The last script added wins.
    await page.addInitScript((m) => localStorage.setItem("mui-mode", m), mode);
    await page.goto("/fitness?tab=calculators&open=scale");
    await expect(page.locator("html")).toHaveAttribute(
      "data-mui-color-scheme",
      mode,
    );
    const scale = page.locator('svg[aria-label^="Running pace scale"]');
    await expect(scale.getByText("Easy pace").first()).toBeVisible({
      timeout: 15_000,
    });

    const faint = await scale.evaluate((svg) => {
      type Rgba = [number, number, number, number];
      const canvas = document.createElement("canvas");
      canvas.width = 1;
      canvas.height = 1;
      const context = canvas.getContext("2d", { willReadFrequently: true });
      if (!context) throw new Error("no 2d canvas");
      // The browser parses the color, whatever syntax the style uses.
      const parse = (css: string): Rgba => {
        context.clearRect(0, 0, 1, 1);
        context.fillStyle = "#000";
        context.fillStyle = css;
        context.fillRect(0, 0, 1, 1);
        const [r, g, b, a] = context.getImageData(0, 0, 1, 1).data;
        return [r, g, b, a / 255];
      };
      const over = (top: Rgba, under: Rgba): Rgba => [
        top[0] * top[3] + under[0] * (1 - top[3]),
        top[1] * top[3] + under[1] * (1 - top[3]),
        top[2] * top[3] + under[2] * (1 - top[3]),
        1,
      ];
      const luminance = ([r, g, b]: Rgba) => {
        const linear = (c: number) => {
          const v = c / 255;
          return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4;
        };
        return 0.2126 * linear(r) + 0.7152 * linear(g) + 0.0722 * linear(b);
      };
      // What is behind the scale: the page color, then each box around it.
      const root = getComputedStyle(document.documentElement);
      let behind = parse(
        root.getPropertyValue("--template-palette-background-default"),
      );
      const around: Element[] = [];
      for (let el = svg.parentElement; el; el = el.parentElement) {
        around.unshift(el);
      }
      for (const el of around) {
        behind = over(parse(getComputedStyle(el).backgroundColor), behind);
      }
      const found = new Set<string>();
      for (const text of svg.querySelectorAll("text")) {
        const ink = over(parse(getComputedStyle(text).fill), behind);
        const [light, dark] = [luminance(ink), luminance(behind)].sort(
          (a, b) => b - a,
        );
        const ratio = (light + 0.05) / (dark + 0.05);
        if (ratio < 4.5) {
          found.add(`${text.textContent}: ${ratio.toFixed(1)} to 1`);
        }
      }
      return [...found];
    });
    expect(faint, `${mode} scheme`).toEqual([]);
  }
});

// Where the logged LT pace falls against the T band, in the words of each tab.
const AGAINST_T = "(\\d+ s per km (slower|faster) than|inside) your T band";
const AGAINST_T_NOTE = new RegExp(`on the Data tab\\. It is ${AGAINST_T}\\.`);
const AGAINST_T_CAPTION = new RegExp(`on the Data tab, ${AGAINST_T}$`);

test("a logged LT pace and the Mod pace show on the Training and Calculators tabs", async ({
  page,
}) => {
  const day = dayFromToday(-4);
  await clearLtPace(page);
  await page.route("**/api/fitness/plan*", (route) =>
    route.fulfill({
      json: { configured: true, runs: [invented(dayFromToday(0), 50)] },
    }),
  );

  await page.goto("/fitness?tab=data&open=thresholds");
  await page.getByLabel("LT pace (m:ss per km)").fill("5:40");
  await page.getByLabel("LT pace test date").fill(day);
  await page.getByRole("button", { name: "Log LT pace" }).click();
  await expect(
    page.getByText(`LT pace 5:40/km from ${day} logged and in use.`),
  ).toBeVisible({ timeout: 15_000 });

  // The Training tab: Mod after E, and LT after T, each with its belt speed.
  await page.goto("/fitness?tab=training");
  const table = page
    .getByRole("region", { name: "Daniels plan" })
    .getByRole("table", { name: "Your training paces" });
  await expect(table.getByRole("rowheader")).toHaveText(
    [
      "E Easy",
      "Mod Moderate",
      "M Marathon",
      "T Threshold",
      "LT Lactate threshold",
      "I Interval",
      "R Repetition",
    ],
    { timeout: 15_000 },
  );
  // 340 s per km is 10.6 km/h on the flat. The belt is slower on an incline.
  await expect(table.getByRole("row").nth(5)).toHaveText(
    /^LT Lactate threshold5:4010\.\d$/,
  );
  await expect(table.getByRole("row").nth(2)).toHaveText(
    /^Mod Moderate\d:\d\d to \d:\d\d\d{1,2}\.\d to \d{1,2}\.\d$/,
  );
  const card = page.getByRole("region", { name: "Your training paces" });
  await expect(card).toContainText("faster than the middle of your E band");
  await expect(card).toContainText(
    "LT is the lactate threshold pace you logged from your test, on the Data tab.",
  );
  await expect(card).toContainText(AGAINST_T_NOTE);
  // Every speed is to one decimal, as a treadmill shows it, and so is the
  // VDOT. The Calculators tab prints the same strings, checked below.
  const trainingSpeeds = await table
    .locator("tbody tr td:last-child")
    .allTextContents();
  expect(trainingSpeeds).toHaveLength(7);
  for (const speed of trainingSpeeds) {
    expect(speed).toMatch(/^\d{1,2}\.\d( to \d{1,2}\.\d)?$/);
  }
  const trainingVdot = /VDOT today, (\d+\.\d),/.exec(
    (await card.textContent()) ?? "",
  )?.[1];
  expect(trainingVdot).toBeTruthy();
  // Seven rows fit a phone's width. They fit 320 px too, where each name may
  // wrap and the text is smaller: the table stood 51 px past its card there.
  const desktop = page.viewportSize();
  for (const width of [402, 375, 320]) {
    await page.setViewportSize({ width, height: 812 });
    // The narrow layout starts under 375 px. At 375 px and wider every cell
    // is 14 px, and each name but the long LT name is on one line, so those
    // six rows have one height.
    if (width >= 375) {
      const rows = await table.locator("tbody tr").evaluateAll((all) =>
        all.map((row) => ({
          name: row.textContent ?? "",
          height: row.getBoundingClientRect().height,
          fonts: [...(row as HTMLTableRowElement).cells].map(
            (cell) => getComputedStyle(cell).fontSize,
          ),
        })),
      );
      expect(rows).toHaveLength(7);
      for (const row of rows)
        expect(row.fonts).toEqual(["14px", "14px", "14px"]);
      const oneLine = rows
        .filter((row) => !row.name.startsWith("LT"))
        .map((row) => row.height);
      expect(oneLine).toHaveLength(6);
      expect(Math.max(...oneLine) - Math.min(...oneLine)).toBeLessThanOrEqual(
        0.5,
      );
    }
    const fit = await table.evaluate((element) => {
      const content = element.closest(".MuiCardContent-root") as HTMLElement;
      const inner =
        content.getBoundingClientRect().right -
        Number.parseFloat(getComputedStyle(content).paddingRight);
      return element.getBoundingClientRect().right - inner;
    });
    expect(fit).toBeLessThanOrEqual(0.5);
    // Each pace's name keeps the gap to its first value that the values keep
    // between themselves. "Mod Moderate" is the longest name on one line, and
    // it stood 4 px from its pace on his iPhone.
    const gaps = await table.locator("tbody tr").evaluateAll((rows) =>
      rows.map((row) => {
        const edges = [...(row as HTMLTableRowElement).cells].map((cell) => {
          const range = document.createRange();
          range.selectNodeContents(cell);
          const rects = [...range.getClientRects()];
          return {
            left: Math.min(...rects.map((r) => r.left)),
            right: Math.max(...rects.map((r) => r.right)),
          };
        });
        return {
          afterName: edges[1].left - edges[0].right,
          betweenValues: edges[2].left - edges[1].right,
        };
      }),
    );
    expect(gaps).toHaveLength(7);
    const betweenValues = Math.min(...gaps.map((gap) => gap.betweenValues));
    expect(betweenValues).toBeGreaterThanOrEqual(7.5);
    expect(
      Math.min(...gaps.map((gap) => gap.afterName)),
    ).toBeGreaterThanOrEqual(betweenValues - 0.5);
  }
  // The table's own edges carry no padding, in the heading row too.
  const outer = await table.locator("tr").evaluateAll((rows) =>
    rows.map((row) => {
      const cells = [...(row as HTMLTableRowElement).cells];
      return [
        getComputedStyle(cells[0]).paddingLeft,
        getComputedStyle(cells[cells.length - 1]).paddingRight,
      ];
    }),
  );
  expect(outer).toHaveLength(8);
  for (const edge of outer) expect(edge).toEqual(["0px", "0px"]);
  if (desktop) await page.setViewportSize(desktop);

  // The Calculators tab: the same rows in the same order as the Training
  // tab, LT directly after T, and the LT pace as a mark on the scale.
  await page.goto("/fitness?tab=calculators");
  await page
    .getByRole("button", { name: "Today's training paces (Daniels)" })
    .click();
  const list = page.getByRole("region", {
    name: "Today's training paces (Daniels)",
  });
  await expect(list.locator("p strong")).toHaveText(
    [
      "E · Easy:",
      "Mod · Moderate:",
      "M · Marathon:",
      "T · Threshold:",
      "LT · Lactate threshold:",
      "I · Interval:",
      "R · Repetition:",
    ],
    { timeout: 15_000 },
  );
  const lactate = list
    .locator("p")
    .filter({ hasText: "LT · Lactate threshold:" });
  await expect(lactate).toContainText(/5:40\/km · 10\.\d km\/h/);
  await expect(lactate).toContainText(AGAINST_T_CAPTION);
  // Each band reads faster end first here too, in min per km and in km/h,
  // the same direction as the Training tab's table.
  const lines = await list.locator("p").allTextContents();
  const ranges = lines.flatMap((line) => {
    const found = line.match(
      /(\d+):(\d\d)\/km to (\d+):(\d\d)\/km · ([\d.]+) to ([\d.]+) km\/h/,
    );
    return found ? [found.slice(1).map(Number)] : [];
  });
  expect(ranges).toHaveLength(6);
  for (const [min, sec, toMin, toSec, kmh, toKmh] of ranges) {
    expect(min * 60 + sec).toBeLessThan(toMin * 60 + toSec);
    expect(kmh).toBeGreaterThan(toKmh);
  }
  // Neb, 2026-12-31: "fix the rounding mismatches too". This tab dropped the
  // ".0" of a whole speed and named the VDOT to no decimal.
  const listed = await list
    .locator("p")
    .filter({ has: page.locator("strong") })
    .allTextContents();
  expect(
    listed.map((line) => / · ([\d.]+(?: to [\d.]+)?) km\/h/.exec(line)?.[1]),
  ).toEqual(trainingSpeeds);
  await expect(list).toContainText(`from your current VDOT ${trainingVdot}.`);
  await page.getByRole("button", { name: "Pace scale" }).click();
  const scale = page.locator('svg[aria-label^="Running pace scale"]');
  await expect(scale.getByText("Lactate threshold pace")).toBeVisible({
    timeout: 15_000,
  });
  const outside = await scale.evaluate((svg) => {
    const box = (svg as SVGSVGElement).viewBox.baseVal;
    return [...svg.querySelectorAll("text")]
      .filter((text) => {
        const b = (text as SVGTextElement).getBBox();
        return (
          b.x < box.x ||
          b.y < box.y ||
          b.x + b.width > box.x + box.width ||
          b.y + b.height > box.y + box.height
        );
      })
      .map((text) => text.textContent);
  });
  expect(outside).toEqual([]);
  // Removing the entry takes the LT row and line away again.
  await page.goto("/fitness?tab=data&open=thresholds");
  const remove = page.getByRole("button", {
    name: `Remove LT pace 5:40/km from ${day}`,
  });
  await remove.click();
  await expect(remove).toHaveCount(0);
  await page.goto("/fitness?tab=training");
  await expect(table.getByRole("rowheader")).toHaveCount(6, {
    timeout: 15_000,
  });
  await expect(table.getByText("LT Lactate threshold")).toHaveCount(0);
});

// On his iPhone five of the card's lines wrapped before the speed, and each
// second line began with the dot that joins a pace to its speed.
test("a pace line that wraps on a phone starts its second line with the speed", async ({
  page,
}) => {
  await page.goto("/fitness?tab=calculators");
  await page
    .getByRole("button", { name: "Today's training paces (Daniels)" })
    .click();
  const list = page.getByRole("region", {
    name: "Today's training paces (Daniels)",
  });
  const rows = list.locator("p").filter({ has: page.locator("strong") });
  // Six bands, and a seventh line while an LT pace is logged.
  await expect(rows.nth(5)).toBeVisible({ timeout: 15_000 });
  const measure = () =>
    rows.evaluateAll((elements) =>
      elements.map((row) => {
        // One entry per character of the line, in reading order.
        const chars: { node: Text; offset: number; char: string }[] = [];
        const walker = document.createTreeWalker(row, NodeFilter.SHOW_TEXT);
        for (let node = walker.nextNode(); node; node = walker.nextNode()) {
          const text = node.textContent ?? "";
          for (let offset = 0; offset < text.length; offset += 1) {
            chars.push({ node: node as Text, offset, char: text[offset] });
          }
        }
        const box = (index: number) => {
          const range = document.createRange();
          range.setStart(chars[index].node, chars[index].offset);
          range.setEnd(chars[index].node, chars[index].offset + 1);
          return range.getBoundingClientRect();
        };
        // The first dot is in the name. The second joins pace and speed.
        const dotAt = chars.flatMap((entry, index) =>
          entry.char === "·" ? [index] : [],
        )[1];
        let paceEndAt = dotAt - 1;
        while (chars[paceEndAt].char.trim() === "") paceEndAt -= 1;
        let speedAt = dotAt + 1;
        while (chars[speedAt].char.trim() === "") speedAt += 1;
        const dot = box(dotAt);
        const paceEnd = box(paceEndAt);
        const speed = box(speedAt);
        const left = row.getBoundingClientRect().left;
        return {
          wrapped: speed.top > paceEnd.top + 3,
          // A dot left of the row's edge is clipped, so nobody sees it.
          dotShows: dot.right > left + 0.5,
          clips: getComputedStyle(row).overflowX !== "visible",
          dotOnPaceLine: Math.abs(dot.top - paceEnd.top) <= 3,
          dotAfterPace: dot.left - paceEnd.right,
          speedAfterDot: speed.left - dot.right,
          speedFromEdge: speed.left - left,
        };
      }),
    );

  // On a desktop every line is one line, with the dot between the two.
  await page.setViewportSize({ width: 1280, height: 900 });
  const wide = await measure();
  for (const line of wide) {
    expect(line.wrapped).toBe(false);
    expect(line.dotShows).toBe(true);
    expect(line.dotOnPaceLine).toBe(true);
    expect(line.dotAfterPace).toBeGreaterThanOrEqual(2);
    expect(line.speedAfterDot).toBeGreaterThanOrEqual(2);
  }

  // On a phone a line that wraps starts its second line with the speed,
  // flush with the edge. A line that still fits keeps its dot.
  await page.setViewportSize({ width: 375, height: 812 });
  const narrow = await measure();
  expect(narrow.filter((line) => line.wrapped).length).toBeGreaterThan(0);
  for (const line of narrow) {
    if (line.wrapped) {
      expect(line.dotShows).toBe(false);
      expect(line.clips).toBe(true);
      expect(Math.abs(line.speedFromEdge)).toBeLessThanOrEqual(0.5);
    } else {
      expect(line.dotShows).toBe(true);
      expect(line.dotOnPaceLine).toBe(true);
      expect(line.dotAfterPace).toBeGreaterThanOrEqual(2);
      expect(line.speedAfterDot).toBeGreaterThanOrEqual(2);
    }
  }
});

test("the week's speeds and the pace table come from one VDOT, before and after a race", async ({
  page,
}) => {
  // No stub here. Local compose serves a made-up calendar
  // (FakeIntervalsIcu.cs) whose text holds Easy at 9.0 to 8.0 km/h on every
  // run, as a real calendar holds the speeds of the day it was written.
  const name = `Plan speeds e2e ${Date.now()}`;
  const plan = page.getByRole("region", { name: "Daniels plan" });
  const table = plan.getByRole("table", { name: "Your training paces" });
  const week = plan.getByRole("region", { name: "The week" });

  /** One band of the pace table: "6:40 to 7:30" and "9.2 to 7.7". */
  const band = async (row: RegExp) => {
    const [pace, speed] = await table
      .getByRole("row", { name: row })
      .getByRole("cell")
      .allTextContents();
    return { pace, speed };
  };

  /** Today's run and every run of next week print the table's numbers. */
  const agree = async () => {
    await page.goto("/fitness?tab=training");
    await expect(table.getByRole("rowheader").first()).toHaveText("E Easy", {
      timeout: 15_000,
    });
    const easy = await band(/^E Easy/);
    const moderate = await band(/^Mod Moderate/);
    const repetition = await band(/^R Repetition/);
    expect(easy.speed).toMatch(/^\d{1,2}\.\d to \d{1,2}\.\d$/);

    const today = plan.getByRole("region", { name: "Today's run" });
    await expect(today).toContainText(`${easy.speed} km/h`);
    await expect(today).toContainText(`${easy.pace}/km`);

    await week.getByRole("button", { name: "Week after" }).click();
    // Each run's line gives a speed and its pace. All 7 runs hold Easy.
    const line = (speed: string, pace: string) =>
      week.getByText(`${speed} km/h, ${pace}/km`, { exact: true });
    await expect(line(easy.speed, easy.pace)).toHaveCount(7);
    // Wednesday holds the other two letters. A repetition is one speed, the
    // slow end of R, so the belt is set once.
    const slowEnd = repetition.speed.split(" to ")[1];
    await expect(line(moderate.speed, moderate.pace)).toHaveCount(1);
    await expect(line(slowEnd, repetition.pace)).toHaveCount(1);
    const quality = week
      .getByRole("heading", { level: 4 })
      .filter({ hasText: "Q2" });
    await expect(quality).toHaveCount(1);
    await expect(quality).toContainText(`${moderate.speed} km/h`);
    await expect(quality).toContainText(`${slowEnd} km/h`);
    return easy;
  };

  const before = await agree();
  const entered = await page.request.post("/api/fitness/races", {
    data: {
      date: new Date().toISOString().slice(0, 10),
      name,
      distanceMeters: 5000,
      seconds: 16 * 60,
      altitudeMeters: null,
    },
  });
  expect(entered.ok()).toBe(true);

  try {
    const after = await agree();
    // A 16:00 5 km is faster than any VDOT this copy starts from.
    expect(after.speed).not.toBe(before.speed);
    expect(Number.parseFloat(after.speed)).toBeGreaterThan(
      Number.parseFloat(before.speed),
    );

    // The calendar's own text is now behind, and the page says by how much.
    await plan.getByRole("button", { name: "Paces on the calendar" }).click();
    await expect(plan).toContainText(
      new RegExp(
        `The calendar still has Easy at 9\\.0 to 8\\.0 km/h on 2[012] runs from today on\\. Your VDOT today, \\d+\\.\\d, gives Easy at ${after.speed.replaceAll(".", "\\.")} km/h\\.`,
      ),
    );
    await expect(
      plan.getByRole("table", { name: "Paces from today on" }),
    ).toContainText(after.speed);
  } finally {
    const summary = await (
      await page.request.get("/api/fitness/summary")
    ).json();
    for (const effort of summary.efforts ?? []) {
      if (effort.name === name && effort.id) {
        await page.request.delete(
          `/api/fitness/races/${encodeURIComponent(effort.id)}`,
        );
      }
    }
  }
});

test("a calendar that does not answer says so and reads again", async ({
  page,
}) => {
  let asked = 0;
  await page.route("**/api/fitness/plan*", (route) => {
    asked += 1;
    return asked === 1
      ? route.fulfill({ status: 502, body: "" })
      : route.fulfill({
          json: { configured: true, runs: [invented(dayFromToday(0), 50)] },
        });
  });
  await page.goto("/fitness?tab=training");
  const plan = page.getByRole("region", { name: "Daniels plan" });
  await plan
    .getByRole("button", { name: "Try again" })
    .click({ timeout: 15_000 });
  await expect(plan.getByRole("region", { name: "Today's run" })).toContainText(
    "50 min",
  );
});

// A number the server refuses comes back as its own sentence.
test("the pace calculator says which number is out of range", async ({
  page,
}) => {
  await page.goto("/fitness?tab=calculators&open=calculator");
  const card = page.getByRole("region", { name: "Pace calculator" });
  await expect(card).toBeVisible({ timeout: 15_000 });

  await card.getByLabel("Race distance").fill("5 km");
  await card.getByLabel("Race time").fill("17:45");
  await card.getByLabel("Rep distance").fill("50");
  await card.getByRole("button", { name: "Calculate" }).click();

  await expect(card.getByText("Rep distance 100 m to 5 km.")).toBeVisible();
});

test("the Calculators tab opens with its sections closed, and the scale shows both systems with every label inside it", async ({
  page,
}) => {
  await page.goto("/fitness?tab=calculators");
  // Every section on the tab starts closed, with its heading in view.
  for (const name of [
    "Pace scale",
    "Good times",
    "Today's training paces (Daniels)",
    "Pace calculator",
  ]) {
    await expect(page.getByRole("button", { name })).toHaveAttribute(
      "aria-expanded",
      "false",
      { timeout: 15_000 },
    );
  }
  await page.getByRole("button", { name: "Pace scale" }).click();
  const scale = page.locator('svg[aria-label^="Running pace scale"]');
  await expect(scale).toBeVisible({ timeout: 15_000 });
  await expect(scale.getByText("Marathon · 2:00:35 Kiptum")).toBeVisible();
  await expect(scale.getByText("2:51 /km · 4:36 /mi")).toBeVisible();
  await expect(scale.getByText("Highway · 100 km/h")).toBeVisible();
  await expect(scale.getByText("62 mph")).toBeVisible();
  await expect(
    page.getByText("min/km = 60 ÷ km/h. min/mile = min/km × 1.61."),
  ).toBeVisible();

  const calculator = page.getByRole("button", { name: "Pace calculator" });
  await expect(calculator).toHaveAttribute("aria-expanded", "false");
  await calculator.click();
  await expect(
    page
      .getByRole("region", { name: "Pace calculator" })
      .getByLabel("Race time"),
  ).toBeVisible();

  // A label past the viewBox is cut off. On 14 Dec 2026 two owner marks
  // ran past the left edge.
  const outside = await scale.evaluate((svg) => {
    const box = (svg as SVGSVGElement).viewBox.baseVal;
    return [...svg.querySelectorAll("text")]
      .filter((text) => {
        const b = (text as SVGTextElement).getBBox();
        return (
          b.x < box.x ||
          b.y < box.y ||
          b.x + b.width > box.x + box.width ||
          b.y + b.height > box.y + box.height
        );
      })
      .map((text) => text.textContent);
  });
  expect(outside).toEqual([]);
});

test("the Calculators tab's good times open from their heading and fit the screen", async ({
  page,
}) => {
  await page.goto("/fitness?tab=calculators");
  const heading = page.getByRole("button", { name: "Good times" });
  await expect(heading).toHaveAttribute("aria-expanded", "false", {
    timeout: 15_000,
  });
  await heading.click();
  const table = page.getByRole("region", { name: "Good times table" });
  await expect(table.getByText("4:15.04")).toBeVisible();
  const road = page.getByRole("region", { name: "Road times table" });
  await expect(road.getByText("2:56:53")).toBeVisible();
  await expect(
    page.getByRole("link", { name: "MPSSAA region results page" }),
  ).toBeVisible();
  // On a phone the table scrolls inside its own box. The page never does.
  const overflow = await page.evaluate(
    () => document.documentElement.scrollWidth - window.innerWidth,
  );
  expect(overflow).toBeLessThanOrEqual(0);

  // The road rows compare within a race. The caveat's link opens the
  // calculator, which gives one runner's equivalents, and brings it into view.
  await page.getByRole("link", { name: "Pace calculator" }).click();
  const calculator = page.getByRole("button", { name: "Pace calculator" });
  await expect(calculator).toHaveAttribute("aria-expanded", "true");
  // The heading lands below the floating app bar, not under it, and the
  // section being read above stays open. On 14 Dec 2026 Good times folded
  // up after the scroll and left the heading 63 px above the window.
  await expect(heading).toHaveAttribute("aria-expanded", "true");
  const barBottom = await page
    .locator("header")
    .first()
    .evaluate((el) => el.getBoundingClientRect().bottom);
  await expect
    .poll(() =>
      calculator.evaluate((el) => Math.round(el.getBoundingClientRect().top)),
    )
    .toBeGreaterThanOrEqual(Math.floor(barBottom));
  await expect(calculator).toBeInViewport({ ratio: 1 });
});

// The calculator shows once its goals and first answer are in, then unfolds. A
// click before it stops moving lands beside its target.
async function calculatorSettled(page: Page) {
  await expect(
    page.getByRole("button", { name: /^Set to my goal/ }),
  ).toBeVisible({ timeout: 15_000 });
  await still(page.getByRole("button", { name: "Good times" }));
}

// Three equal readings, 100 ms apart, of the element's place on the screen.
async function still(target: Locator) {
  const readings: string[] = [];
  await expect
    .poll(
      async () => {
        const box = await target.boundingBox();
        readings.push(JSON.stringify(box));
        const last = readings.slice(-3);
        return box !== null && last.length === 3 && new Set(last).size === 1;
      },
      { intervals: [100] },
    )
    .toBe(true);
}

// On 29 Dec 2026 the link left an open calculator 2,652 px above the window,
// because the section scrolled only as it opened.
for (const state of ["closed", "open"]) {
  test(`the good times' link brings a calculator that is ${state} to the top`, async ({
    page,
  }) => {
    await page.goto("/fitness?tab=calculators");
    const calculator = page.getByRole("button", { name: "Pace calculator" });
    await expect(calculator).toBeVisible({ timeout: 15_000 });
    if (state === "open") {
      await calculator.click();
      await calculatorSettled(page);
    }
    await page.getByRole("button", { name: "Good times" }).click();
    const link = page.getByRole("link", { name: "Pace calculator" });
    // Twice, because the second click always finds the section open.
    for (let click = 1; click <= 2; click++) {
      await still(link);
      await link.click();
      await expect(calculator).toHaveAttribute("aria-expanded", "true");
      // scrollMarginTop in Part.tsx: below the floating app bar.
      await expect
        .poll(() =>
          calculator.evaluate((el) =>
            Math.round(el.getBoundingClientRect().top),
          ),
        )
        .toBe(96);
      await calculatorSettled(page);
    }
  });
}

// The goals arrived 1.1 s after the section opened and pushed it down 36 px,
// 116 px on a phone. Each tap then moved the sections below it twice.
for (const width of [1280, 390]) {
  test(`the pace calculator stays still as its answers arrive, ${width} px wide`, async ({
    page,
  }) => {
    await page.setViewportSize({ width, height: 844 });
    await page.route(/api\/fitness\/(goals|calculator)/, async (route) => {
      const wait = route.request().url().includes("/goals") ? 2_500 : 700;
      await new Promise((done) => setTimeout(done, wait));
      await route.continue();
    });
    await page.goto("/fitness?tab=calculators");
    await page.getByRole("button", { name: "Pace calculator" }).click();
    const card = page.getByRole("region", { name: "Pace calculator" });
    await expect(card.getByRole("table", { name: "Paces" })).toBeVisible({
      timeout: 15_000,
    });
    // Where each part starts on the page, below the calculator included.
    const places = () =>
      page.evaluate(() =>
        [...document.querySelectorAll("table, h6, form button, button, p")]
          .filter((el) =>
            /^(Distance|Targets for|Assumptions|Sources|Arithmetic|Good times)/.test(
              el.textContent ?? "",
            ),
          )
          .concat([...document.querySelectorAll(".MuiTypography-subtitle1")])
          .map((el) => {
            const top = el.getBoundingClientRect().top + window.scrollY;
            return `${el.textContent?.slice(0, 20)} ${Math.round(top)}`;
          }),
      );
    await still(page.getByRole("button", { name: "Good times" }));
    const opened = await places();
    await page.waitForTimeout(3_000);
    expect(await places()).toEqual(opened);

    const calculating = card.getByRole("progressbar");
    for (const name of [/^Set to my goal/, "Reset to my fitness"]) {
      await card.getByRole("button", { name }).click();
      await expect(calculating).toBeVisible();
      const tapped = await places();
      await expect(calculating).toHaveCount(0);
      expect(await places()).toEqual(tapped);
    }
  });
}

test("a section opened by hand does not scroll the page, even with its link in the address", async ({
  page,
}) => {
  await page.goto("/fitness?tab=calculators#calculators-calculator");
  const calculator = page.getByRole("button", { name: "Pace calculator" });
  await expect(calculator).toHaveAttribute("aria-expanded", "false", {
    timeout: 15_000,
  });
  await calculator.scrollIntoViewIfNeeded();
  const top = () =>
    calculator.evaluate((el) => Math.round(el.getBoundingClientRect().top));
  const before = await top();
  expect(before).not.toBe(96);
  await calculator.click();
  await expect(page.getByRole("table", { name: "Paces" })).toBeVisible();
  // Past the accordion's transition, which scrolls again when it ends.
  await page.waitForTimeout(1_000);
  expect(await top()).toBe(before);
});

// A click within moments of the hover closed the meaning it should show.
test("a pace heading's meaning stays after a click, and shows on focus", async ({
  page,
}) => {
  await page.goto("/fitness?tab=calculators&open=calculator");
  const table = page.getByRole("table", { name: "Paces" });
  await expect(table).toBeVisible({ timeout: 15_000 });
  const info = table.getByRole("button", { name: "What Race, Riegel means" });
  const tip = page.getByRole("tooltip");
  await calculatorSettled(page);
  await info.hover();
  await expect(tip).toContainText("Riegel");
  await info.click();
  await page.waitForTimeout(500);
  await expect(tip).toContainText("Riegel");
  await page.getByText("Paces", { exact: true }).click();
  await expect(tip).toHaveCount(0);

  // A real Tab: Firefox and WebKit do not count a script's focus after a
  // click as keyboard focus.
  await table.getByRole("button", { name: "What Per km means" }).focus();
  await page.keyboard.press("Tab");
  await expect(info).toBeFocused();
  await expect(tip).toContainText("Riegel");
  await page.keyboard.press("Enter");
  await page.waitForTimeout(500);
  await expect(tip).toContainText("Riegel");
  await page.keyboard.press("Escape");
  await expect(tip).toHaveCount(0);
});

test.describe("on a touch screen", () => {
  test.use({ hasTouch: true, viewport: { width: 390, height: 844 } });

  // MUI hid a tapped meaning 1.5 s after the finger lifted.
  test("a pace heading's meaning stays until a tap elsewhere", async ({
    page,
  }) => {
    await page.goto("/fitness?tab=calculators&open=calculator");
    const table = page.getByRole("table", { name: "Paces" });
    await expect(table).toBeVisible({ timeout: 15_000 });
    const tip = page.getByRole("tooltip");
    const info = table.getByRole("button", { name: "What Distance means" });
    await calculatorSettled(page);
    await info.tap();
    await expect(tip).toContainText("The length of a piece of the race");
    await page.waitForTimeout(2_500);
    await expect(tip).toContainText("The length of a piece of the race");
    await page.getByText("Paces", { exact: true }).tap();
    await expect(tip).toHaveCount(0);
  });
});

// A what-if race shows beside current fitness, and one button goes back.
test("the pace calculator compares a what-if race with now and resets", async ({
  page,
}) => {
  await page.goto("/fitness?tab=calculators&open=calculator");
  const card = page.getByRole("region", { name: "Pace calculator" });
  await expect(card).toBeVisible({ timeout: 15_000 });
  const table = card.getByRole("table", { name: "Paces" });
  await expect(table).toBeVisible();
  const headings = [
    "Distance",
    "Split in race",
    "Race, Daniels",
    "Per km",
    "Race, Riegel",
    "Race now",
    "Gap",
  ];
  await expect(table.getByRole("columnheader")).toHaveText(headings);
  // Each heading says what it means on a tap.
  await table.getByRole("button", { name: "What Race, Riegel means" }).click();
  await expect(page.getByRole("tooltip")).toContainText("Riegel");
  await card.getByText("Paces", { exact: true }).click();
  await expect(page.getByRole("tooltip")).toHaveCount(0);
  // Column 6 is Race now.
  const youNow = table
    .getByRole("row", { name: /^5 km/ })
    .getByRole("cell")
    .nth(5);
  await expect(youNow).toHaveText("-");

  await card.getByLabel("Race distance").fill("2 mi");
  await card.getByLabel("Race time").fill("14:30");
  await card.getByRole("button", { name: "Calculate" }).click();

  // The same columns, now filled.
  await expect(youNow).toHaveText(/^\d+:\d\d$/);
  await expect(table.getByRole("columnheader")).toHaveText(headings);
  await expect(card.getByLabel("What-if against now")).toContainText(
    "You now: VDOT",
  );

  await card.getByRole("button", { name: "Reset to my fitness" }).click();
  await expect(youNow).toHaveText("-");
  await expect(table.getByRole("columnheader")).toHaveText(headings);
  await expect(card.getByLabel("Race time")).toHaveValue("");
});

test("a long race name stays inside the pace scale", async ({ page }) => {
  // On 14 Dec 2026 a race name 41 characters long ran past the scale's
  // edge. A label now wraps inside its column, so the name is read from
  // the mark and may span several lines.
  const name = `Riverside loop certified course e2e ${Date.now()}`;
  const day = new Date().toISOString().slice(0, 10);
  await page.goto("/fitness?tab=calculators");
  const entered = await page.request.post("/api/fitness/races", {
    data: {
      date: day,
      name,
      distanceMeters: 8046.72,
      seconds: 37 * 60 + 30,
      altitudeMeters: null,
    },
  });
  expect(entered.ok()).toBe(true);

  try {
    await page.goto("/fitness?tab=calculators&open=scale");
    const scale = page.locator('svg[aria-label^="Running pace scale"]');
    const mark = scale.locator(`[data-mark="own"][data-title^="${name}"]`);
    await expect(mark.locator("text").first()).toBeVisible({
      timeout: 15_000,
    });
    expect((await mark.locator("text").allTextContents()).join(" ")).toContain(
      name,
    );
    const outside = await scale.evaluate((svg) => {
      const box = (svg as SVGSVGElement).viewBox.baseVal;
      return [...svg.querySelectorAll("text")]
        .filter((text) => {
          const b = (text as SVGTextElement).getBBox();
          return (
            b.x < box.x ||
            b.y < box.y ||
            b.x + b.width > box.x + box.width ||
            b.y + b.height > box.y + box.height
          );
        })
        .map((text) => text.textContent);
    });
    expect(outside).toEqual([]);
  } finally {
    const summary = await (
      await page.request.get("/api/fitness/summary")
    ).json();
    for (const effort of summary.efforts ?? []) {
      if (effort.name === name && effort.id) {
        await page.request.delete(
          `/api/fitness/races/${encodeURIComponent(effort.id)}`,
        );
      }
    }
  }
});

// On 2026-12-31 the sentence over Two at once described a line while
// the chart drew none, and the chart drew the word "target" and its time
// beside no line. The target was faster than every time on the field. The
// checks are soft, so one run names every case that is wrong.
/** Opens the forecast's Two at once part and gives its field. */
async function openTwoAtOnce(page: Page) {
  await page.goto("/fitness?tab=calculators&open=projection");
  const row = page.getByRole("button", { name: "Two at once" });
  await expect(row).toBeVisible({ timeout: 15_000 });
  // A click that lands before the page hydrates opens nothing.
  await expect(async () => {
    if ((await row.getAttribute("aria-expanded")) === "false") {
      await row.click();
    }
    await expect(row).toHaveAttribute("aria-expanded", "true", {
      timeout: 1_000,
    });
  }).toPass({ timeout: 15_000 });
  return page.locator(
    'svg[aria-label^="Predicted race time over"][aria-label*=" and "]',
  );
}

test("Two at once names the target's line only when the field draws one", async ({
  page,
}) => {
  test.setTimeout(120_000);
  const field = await openTwoAtOnce(page);
  const note = page.getByText(
    /is faster\..*Pick a point on the field to move both/,
  );
  const line = field.locator('path[fill="none"][stroke-width="2.5"]');
  const word = field.locator("text").filter({ hasText: /^target / });
  const clock = (seconds: number) =>
    `${Math.floor(seconds / 60)}:${String(Math.round(seconds % 60)).padStart(2, "0")}`;
  const seconds = (said: string) =>
    said.split(":").reduce((sum, part) => sum * 60 + Number(part), 0);
  /** The field's fastest and slowest times, from its color key. */
  const range = async () => {
    const said = await field
      .locator("text")
      .filter({ hasText: /^(Fastest|Slowest) \d+:\d\d(:\d\d)?$/ })
      .allTextContents();
    const times = said.map((word) => seconds(word.split(" ")[1]));
    return { fastest: Math.min(...times), slowest: Math.max(...times) };
  };
  const setTarget = async (value: number) => {
    const box = page.getByLabel("Target time");
    await box.fill(clock(value));
    await box.blur();
  };

  // The forecast opens solving for the race time, which sets no target.
  await expect(field).toBeVisible({ timeout: 15_000 });
  await expect(line, "race time is the answer").toHaveCount(0);
  await expect(word, "race time is the answer").toHaveCount(0);
  await expect
    .soft(note, "race time is the answer")
    .toHaveText(
      /^(Darker|Brighter) is faster\. Pick a point on the field to move both factors there\.$/,
    );
  await expect
    .soft(field, "race time is the answer")
    .not.toHaveAttribute("aria-label", /line that hits the target/);

  // Solving for a factor sets the target and takes that factor off the axes.
  await page.getByRole("combobox", { name: "Solve for" }).click();
  await page.getByRole("option", { name: "Weekly hours" }).click();
  await expect(field).toHaveAttribute(
    "aria-label",
    /^Predicted race time over date and /,
    { timeout: 15_000 },
  );
  const { fastest, slowest } = await range();
  expect(slowest - fastest, "the field spans a range").toBeGreaterThan(20);
  // With the target the page opens on, the word is there only with its line.
  expect
    .soft(
      (await word.count()) > 0,
      `the target the page opens on, on a field of ${clock(fastest)} to ${clock(slowest)}: the word is drawn`,
    )
    .toBe((await line.count()) > 0);

  // A target on the field: the line, its word, and the sentence that names it.
  const inside = Math.round((fastest + slowest) / 2);
  await setTarget(inside);
  await expect(word, "a target on the field").toHaveText(
    `target ${clock(inside)}`,
    { timeout: 15_000 },
  );
  // WebKit reports a segment a tenth of a pixel long as hidden, so the check
  // counts the line's segments.
  await expect
    .poll(() => line.count(), { message: "a target on the field" })
    .toBeGreaterThan(0);
  await expect
    .soft(note, "a target on the field")
    .toContainText(
      "The line is every combination that hits your target exactly.",
    );
  // The sentence names no color. The line's shade differs by scheme.
  await expect.soft(note, "a target on the field").not.toContainText("orange");
  await expect
    .soft(field, "a target on the field")
    .toHaveAttribute("aria-label", /with the line that hits the target$/);

  // A target outside the field: the numbers, no line, and no word.
  for (const [target, said] of [
    [fastest - 60, "No combination on this field reaches your target of"],
    [slowest + 60, "Every combination on this field beats your target of"],
  ] as const) {
    const about = `a target of ${clock(target)} on a field of ${clock(fastest)} to ${clock(slowest)}`;
    await setTarget(target);
    await expect(line, about).toHaveCount(0, { timeout: 15_000 });
    const now = await range();
    await expect
      .soft(note, about)
      .toContainText(
        `${said} ${clock(target)}. Its times run from ${clock(now.fastest)} to ${clock(now.slowest)}.`,
      );
    await expect
      .soft(note, about)
      .not.toContainText("hits your target exactly");
    await expect.soft(word, about).toHaveCount(0);
    await expect
      .soft(field, about)
      .not.toHaveAttribute("aria-label", /line that hits the target/);
  }
});

// A screen reader heard the code's names for the two factors, such as
// "RaceMassKg", and the box a hover opens showed them too.
test("Two at once names its factors as its menus do", async ({ page }) => {
  test.setTimeout(120_000);
  const field = await openTwoAtOnce(page);
  await expect(field).toBeVisible({ timeout: 15_000 });
  const across = page.getByRole("combobox", { name: "Across" });
  const down = page.getByRole("combobox", { name: "Down" });
  const codeName = /[a-z][A-Z]|\bMonths\b/;

  /** The labels and the box follow the two menus as they read now. */
  const followsTheMenus = async () => {
    // WebKit gives a menu no innerText while its section is still opening,
    // so the two menus are read by their text content.
    const a = ((await across.textContent()) ?? "").trim();
    const d = ((await down.textContent()) ?? "").trim();
    const about = `across ${a}, down ${d}`;
    await expect
      .soft(field, about)
      .toHaveAttribute(
        "aria-label",
        new RegExp(
          `^Predicted race time over ${a.toLowerCase()} and ${d.toLowerCase()}(, with the line that hits the target)?$`,
        ),
        { timeout: 15_000 },
      );
    await expect
      .soft(
        page.getByRole("button", {
          name: `Pick a combination of ${a.toLowerCase()} and ${d.toLowerCase()}. Arrow keys move both.`,
          exact: true,
        }),
        about,
      )
      .toBeVisible();
    // The box's own clear rectangle lies over the field, so the pointer is
    // moved with no hit check, once the menu has left the page.
    await expect(page.getByRole("listbox")).toHaveCount(0);
    const box = field.getByTestId("hover-readout");
    // A field that is drawn again drops its box, so the pointer moves onto
    // the field until the box stays and its three lines are read. Each line
    // is read alone, so that the end of one value and the start of the next
    // name do not read as one word.
    let lines: string[] = [];
    await expect(async () => {
      await page.mouse.move(0, 0);
      await field.hover({ force: true });
      await expect(box).toBeVisible({ timeout: 1_500 });
      lines = await box.locator("text").allTextContents();
      expect(lines).toHaveLength(3);
    }).toPass({ timeout: 20_000 });
    expect.soft(lines[1], about).toContain(`${a}: `);
    expect.soft(lines[2], about).toContain(`${d}: `);
    for (const line of lines) {
      expect.soft(line, about).not.toMatch(codeName);
      // A date reads as the answer writes it: its months, then its month.
      if (line.startsWith("Date: ")) {
        expect
          .soft(line, about)
          .toMatch(/^Date: \d+\.\d months \([A-Z][a-z]{2} \d{4}\)$/);
      }
    }
    // The axis of a date is marked with months of a year.
    if (a === "Date" || d === "Date") {
      const words = await field.locator("text").allTextContents();
      expect
        .soft(
          words.filter((word) => /^\d+mo$/.test(word)),
          `${about}, bare counts of months`,
        )
        .toEqual([]);
      expect
        .soft(
          words.filter((word) => /^[A-Z][a-z]{2} \d{4}$/.test(word)).length,
          `${about}, months of a year on the axis`,
        )
        .toBeGreaterThanOrEqual(2);
    }
    return a;
  };

  // The axes the page opens on, then every factor the Across menu offers.
  const seen = [await followsTheMenus()];
  await across.click();
  await expect(page.getByRole("listbox")).toBeVisible();
  const offered = await page.getByRole("option").allInnerTexts();
  await page.keyboard.press("Escape");
  expect(offered.length, "the Across menu offers factors").toBeGreaterThan(1);
  for (const name of offered) {
    if (seen.includes(name)) continue;
    await across.click();
    await page.getByRole("option", { name, exact: true }).click();
    await expect(across).toHaveText(name);
    seen.push(await followsTheMenus());
  }
});
