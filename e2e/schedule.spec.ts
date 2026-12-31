import { readFile } from "node:fs/promises";
import { expect, type Page, test } from "@playwright/test";

// The one public write path, as a visitor meets it: pick a day, pick a
// time, give a name, opt in to texts, book. Under `make e2e` no SMS
// provider is configured (compose.yaml sets no Twilio keys), so the
// confirmation goes to the app's LoggingMessageSender and nothing leaves
// the box. queue.owner.spec.ts reads those messages back from the owner's
// page.
//
// Every visitor project books here at once, on one database. Each takes a
// day of its own, by its place in this list, so no booking moves the times
// another project is choosing from.
const lanes = [
  "chromium",
  "firefox",
  "webkit",
  "phone-chromium",
  "phone-webkit",
];

// "9:15 AM UTC": the time, in the visitor's own zone, named.
const time = /^\d{1,2}:\d{2}\s?(AM|PM)\b/i;

test.beforeEach(async ({ request }) => {
  const state = await (await request.get("/api/scheduling/state")).json();
  expect(state.mode, "an open queue replaces the slots").toBe("slots");
});

// The panel holds a screen of room while the schedule loads. With the
// spinner alone the footer drew 215 px from the top of a phone, and the
// slots then pushed it down: a layout shift of 0.55 in Lighthouse on
// 2026-09-28 (components/SchedulePanel.tsx). The state request is held so
// the loading state can be measured, then let go.
test("the footer stays below the window while the schedule loads", async ({
  page,
}) => {
  let release = () => {};
  const held = new Promise<void>((resolve) => {
    release = resolve;
  });
  await page.route("**/api/scheduling/state**", async (route) => {
    await held;
    await route.continue();
  });
  await page.goto("/schedule", { waitUntil: "domcontentloaded" });
  const height = page.viewportSize()?.height ?? 0;
  const footerTop = async () =>
    (await page.locator("footer").boundingBox())?.y ?? 0;

  await expect(
    page.getByRole("progressbar", { name: "Loading the schedule" }),
  ).toBeVisible();
  expect(await footerTop(), `window ${height}`).toBeGreaterThanOrEqual(height);

  release();
  await expect(
    page
      .locator("button:not([disabled])")
      .filter({ hasText: /^\d{1,2}$/ })
      .first(),
  ).toBeVisible({ timeout: 15_000 });
  expect(await footerTop(), `window ${height}`).toBeGreaterThanOrEqual(height);
});

/**
 * Opens the day `index` places down the list of days on offer, in whichever
 * month it falls, and says what the page calls it.
 */
async function openDay(page: Page, index: number) {
  await page.goto("/schedule");
  const zone = await page.evaluate(
    () => Intl.DateTimeFormat().resolvedOptions().timeZone,
  );
  const { availableDates } = await (
    await page.request.get(
      `/api/scheduling/state?zone=${encodeURIComponent(zone)}`,
    )
  ).json();
  expect(availableDates.length, "days on offer").toBeGreaterThan(index);
  const date = new Date(`${availableDates[index]}T12:00:00Z`);
  const month = date.toLocaleString("en-US", {
    month: "long",
    year: "numeric",
    timeZone: "UTC",
  });
  const dayLabel = date.toLocaleDateString("en-US", {
    weekday: "long",
    month: "long",
    day: "numeric",
    timeZone: "UTC",
  });

  // The calendar first, so the month is read once it is drawn.
  const next = page.getByRole("button", { name: "Next month" });
  await expect(next).toBeVisible({ timeout: 15_000 });
  const heading = page.getByRole("heading", { name: month, exact: true });
  for (let step = 0; step < 3 && !(await heading.isVisible()); step++) {
    await next.click();
  }
  await expect(heading).toBeVisible();
  await page
    .getByRole("button", { name: String(date.getUTCDate()), exact: true })
    .click();

  // The times shown are the chosen day's only once its heading is.
  await expect(
    page.getByRole("heading", { name: dayLabel, exact: true }),
  ).toBeVisible();
  const slots = page.getByRole("button", { name: time });
  await expect(slots.first()).toBeVisible();
  return { dayLabel, slots };
}

/**
 * The first day on offer may be today and half gone. A booking today also
 * takes the hour queue.owner.spec.ts opens its queue in: on 2026-12-31 the
 * calendar showed one open day, today, and that queue had no room.
 */
const FULL_DAY = 1;

test("texts are opt-in, and the number is asked for only once they are", async ({
  page,
  request,
}) => {
  const { slots } = await openDay(page, FULL_DAY);
  await slots.first().click();

  const dialog = page.getByRole("dialog");
  await expect(dialog).toBeVisible();
  const consent = dialog.getByRole("checkbox", {
    name: "Yes, text me about this appointment",
  });
  // A ticked box is not consent. The carriers' review looks for this first.
  await expect(consent).not.toBeChecked();
  await expect(dialog.getByLabel("Mobile number")).toHaveCount(0);

  await consent.check();
  await expect(dialog.getByLabel("Mobile number")).toBeVisible();
  await consent.uncheck();
  await expect(dialog.getByLabel("Mobile number")).toHaveCount(0);

  // The disclosures the consent sits beside, and the pages they link to.
  for (const [name, path] of [
    ["Text message terms", "/sms-terms"],
    ["Privacy policy", "/sms-privacy"],
  ]) {
    await expect(dialog.getByRole("link", { name })).toHaveAttribute(
      "href",
      path,
    );
    expect((await request.get(path)).status(), path).toBe(200);
  }

  await dialog.getByRole("button", { name: "Cancel" }).click();
  await expect(dialog).toBeHidden();
});

test("a visitor books a time with texts and the time is taken", async ({
  page,
  request,
}, info) => {
  const lane = Math.max(0, lanes.indexOf(info.project.name));
  // Day one may be today and half gone. Each lane takes a later one.
  const { dayLabel, slots } = await openDay(page, FULL_DAY + lane);
  const first = slots.first();
  const label = (await first.textContent())?.trim() ?? "";
  const slot = page.getByRole("button", { name: label, exact: true });
  await slot.click();

  const dialog = page.getByRole("dialog");
  await expect(dialog.getByRole("heading")).toHaveText(
    `${dayLabel} at ${label}`,
  );
  await dialog.getByLabel("Your name").fill(`E2E ${info.project.name}`);
  await dialog
    .getByRole("checkbox", { name: "Yes, text me about this appointment" })
    .check();
  await dialog.getByLabel("Mobile number").fill(`(202) 555-01${40 + lane}`);

  // Every booking gets a calendar invite, so the address is required: the
  // browser holds the form until it is filled.
  const email = dialog.getByRole("textbox", { name: "Email" });
  await expect(email).toHaveAttribute("required", "");
  await dialog.getByRole("button", { name: "Book it" }).click();
  await expect(dialog).toBeVisible();
  await email.fill(`e2e-${info.project.name}@example.com`);
  await dialog.getByRole("button", { name: "Book it" }).click();

  await expect(dialog).toBeHidden();
  const booked = page.getByRole("alert").filter({ hasText: "Booked for" });
  await expect(booked).toContainText(label);
  await expect(booked).toContainText(
    `A calendar invite is on its way to e2e-${info.project.name}@example.com.`,
  );
  // Cancel and move happen in the visitor's calendar, and the page says so.
  await expect(booked).toContainText(
    "To cancel, decline the invite. To change the time, propose a new one from the invite.",
  );
  await expect(booked).toContainText("A text confirmation is on its way");
  // The page asks again after a booking, and the time is gone from the day.
  await expect(slot).toHaveCount(0);

  // The calendar file holds the same time the page showed.
  const download = page.waitForEvent("download");
  await booked.getByRole("button", { name: "Add to calendar" }).click();
  const file = await download;
  expect(file.suggestedFilename()).toBe("meeting-with-neb-abera.ics");
  const ics = (await readFile((await file.path()) as string)).toString();
  expect(ics).toContain("BEGIN:VEVENT");
  expect(ics).toMatch(/UID:[0-9a-f]{32}@google\.com/);
  expect(ics).toMatch(/DTSTART:\d{8}T\d{6}Z/);
});

test("a time taken under an open form, a refusal, and offline each say so, with the form kept", async ({
  page,
  request,
  context,
}, info) => {
  const lane = Math.max(0, lanes.indexOf(info.project.name));
  const { slots } = await openDay(page, FULL_DAY);
  // The last times of the day, one to a lane, clear of the tests above.
  await slots.nth((await slots.count()) - 1 - lane).click();
  const dialog = page.getByRole("dialog");
  const email = dialog.getByRole("textbox", { name: "Email" });
  await dialog.getByLabel("Your name").fill("E2E Late");
  await email.fill("e2e-late@example.com");

  // Offline first: nothing is booked and nothing typed is lost.
  await context.setOffline(true);
  await dialog.getByRole("button", { name: "Book it" }).click();
  await expect(dialog.getByText(/Could not reach the site/)).toBeVisible();
  await expect(email).toHaveValue("e2e-late@example.com");
  await context.setOffline(false);

  // Too many bookings from this address in the last minute.
  await page.route("**/api/scheduling/book", (route) =>
    route.fulfill({ status: 429 }),
  );
  await dialog.getByRole("button", { name: "Book it" }).click();
  await expect(
    dialog.getByText("Too many attempts. Please wait a minute and try again."),
  ).toBeVisible();
  await expect(dialog.getByLabel("Your name")).toHaveValue("E2E Late");
  await expect(email).toHaveValue("e2e-late@example.com");
  await page.unroute("**/api/scheduling/book");

  // Somebody else takes it. The page still shows it until its next poll.
  let startsAt = "";
  await page.route("**/api/scheduling/book", async (route) => {
    const body = route.request().postDataJSON();
    startsAt = body.startsAt;
    const other = await request.post("/api/scheduling/book", {
      data: { ...body, name: "E2E Other", email: "e2e-other@example.com" },
    });
    expect(other.status()).toBe(200);
    await route.continue();
  });
  const answered = page.waitForResponse("**/api/scheduling/book");
  await dialog.getByRole("button", { name: "Book it" }).click();
  expect((await answered).status(), startsAt).toBe(409);
  await expect(
    dialog.getByText(/no longer available|just taken/),
  ).toBeVisible();
});

test("the page says so when nothing is free", async ({ page }) => {
  await page.route("**/api/scheduling/state**", async (route) => {
    const response = await route.fetch();
    await route.fulfill({
      response,
      json: {
        ...(await response.json()),
        slots: [],
        availableDates: [],
        selectedDate: null,
      },
    });
  });
  await page.goto("/schedule");
  await expect(
    page.getByText(/There is nothing open at the moment/),
  ).toBeVisible({ timeout: 15_000 });
  // Nothing to pick, so the page does not say to pick one.
  await expect(page.getByText("Pick a time from my calendar.")).toHaveCount(0);
});

test("at twice the text size the page fits and the bar clears the heading", async ({
  page,
}) => {
  await page.goto("/schedule");
  await expect(page.getByRole("button", { name: time }).first()).toBeVisible({
    timeout: 15_000,
  });
  // Through the DOM: the page's policy refuses an added style element.
  await page.evaluate(() => {
    document.documentElement.style.fontSize = "200%";
  });

  const sideways = () =>
    page.evaluate(
      () =>
        document.documentElement.scrollWidth -
        document.documentElement.clientWidth,
    );
  await expect.poll(sideways).toBeLessThanOrEqual(0);
  const bar = await page.getByRole("banner").boundingBox();
  const heading = await page.getByRole("heading", { level: 1 }).boundingBox();
  expect(heading?.y ?? 0).toBeGreaterThanOrEqual(
    (bar?.y ?? 0) + (bar?.height ?? 0),
  );
});

test("in light mode a day with free times stands out from one without", async ({
  page,
}) => {
  await page.goto("/schedule");
  await page.evaluate(() => localStorage.setItem("mui-mode", "light"));
  await page.reload();
  await expect(page.getByRole("button", { name: time }).first()).toBeVisible({
    timeout: 15_000,
  });
  // On the last days of a month the free ones are all on the next page.
  const next = page.getByRole("button", { name: "Next month" });
  if (await next.isEnabled()) await next.click();
  const colors = await page.evaluate(() => {
    const days = [...document.querySelectorAll("main button")].filter(
      (button) => /^\d{1,2}$/.test(button.textContent ?? ""),
    ) as HTMLButtonElement[];
    const color = (element: Element) => getComputedStyle(element).color;
    return {
      free: days
        .filter((day) => !day.disabled && !/contained/.test(day.className))
        .map(color),
      heading: color(document.querySelector("h1") as Element),
    };
  });
  // Free days take the color of the heading, the strongest text there is.
  // They were a gray one step from the gray of the days without.
  expect(colors.free.length).toBeGreaterThan(0);
  for (const free of colors.free) expect(free).toBe(colors.heading);
});
