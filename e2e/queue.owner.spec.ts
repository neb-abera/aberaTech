import { type Browser, expect, type Page, test } from "@playwright/test";
import { openAsOwner } from "./owner-session";
import { holdSchedule } from "./schedule-lock";

// The queue from both sides: the owner opens it on /schedule/admin, a
// visitor joins it from /schedule with texts on, the owner works the line
// and closes it, and /schedule goes back to offering times. The texts go to
// the app's LoggingMessageSender, which compose selects by configuring no
// SMS provider; the owner's Messages card shows each one it took.

test.describe.configure({ mode: "serial" });
holdSchedule();

// A test that runs out of time loses its own cleanup with it: the request in
// its finally block is cut off. On 2026-12-31 that left a queue open for an
// hour, and booking-links.owner.spec.ts on the next engine found no times.
test.afterEach(async ({ page }) => {
  await page.request
    .post("/api/scheduling/admin/session/close")
    .catch(() => undefined);
});

// A number per engine, so the Messages card shows this engine's text and
// not the one the engine before it left. A rerun on the same database adds
// a second, which is why the check below takes the first.
const engines = ["owner-chromium", "owner-firefox", "owner-webkit"];
const line = (project: string) => 47 + Math.max(0, engines.indexOf(project));

test("the owner opens a queue, a visitor joins with texts, the owner works the line and closes it", async ({
  page,
  browser,
}, info) => {
  const session = `E2E queue ${info.project.name}`;
  const phone = `(202) 555-01${line(info.project.name)}`;
  const e164 = `+120255501${line(info.project.name)}`;
  await openAsOwner(page, "/schedule/admin", "text=Signed in as");

  // A run that failed halfway leaves its queue open. Close it first.
  await page.request.post("/api/scheduling/admin/session/close");
  await page.reload();

  try {
    await page.getByLabel("What is this session?").fill(session);
    await page.getByRole("button", { name: "Open the queue" }).click();
    await expect(page.getByText(session)).toBeVisible();
    await expect(page.getByText("0 waiting")).toBeVisible();

    const visitorContext = await browser.newContext();
    const visitor = await visitorContext.newPage();
    await visitor.goto("/schedule");
    await expect(visitor.getByText(session)).toBeVisible({ timeout: 15_000 });
    await expect(
      visitor.getByText("Nobody is waiting. You would be first."),
    ).toBeVisible();
    // A name the owner sees; the next visitor never does.
    await visitor.getByLabel("Your name").fill("E2E Visitor");
    const consent = visitor.getByRole("checkbox", {
      name: "Yes, text me about this appointment",
    });
    await expect(consent).not.toBeChecked();
    await consent.check();
    await visitor.getByLabel("Mobile number").fill(phone);
    await visitor.getByRole("button", { name: "Join the queue" }).click();
    await expect(visitor.getByText("Position 1")).toBeVisible();
    await expect(visitor.getByText("You are next.")).toBeVisible();

    // The owner's page shows the name and the number, and the welcome text
    // the fake sender took.
    await page.reload();
    const entry = page
      .locator("div")
      .filter({ has: page.getByText("E2E Visitor", { exact: true }) })
      .filter({ has: page.getByRole("button", { name: "Start" }) })
      .last();
    await expect(entry).toContainText(e164);
    await expect(page.getByText(`Queue welcome · ${e164}`).first()).toBeVisible(
      {
        timeout: 15_000,
      },
    );

    await entry.getByRole("button", { name: "Start" }).click();
    await expect(page.getByText(/with E2E Visitor now/)).toBeVisible();
    await page.getByRole("button", { name: "Done" }).click();
    await expect(page.getByText("0 waiting.")).toBeVisible();

    await page.getByRole("button", { name: "Close the queue" }).click();
    await expect(page.getByText("No queue is open")).toBeVisible();

    // The same link offers times again, and the visitor's place is gone.
    await visitor.reload();
    await expect(visitor.getByText(session)).toHaveCount(0);
    await expect(
      visitor
        .getByRole("button", { name: /^\d{1,2}:\d{2}\s?(AM|PM)\b/i })
        .first(),
    ).toBeVisible({ timeout: 15_000 });
    await visitorContext.close();
  } finally {
    await page.request.post("/api/scheduling/admin/session/close");
  }
});

test("a visitor who leaves the queue is off the owner's list", async ({
  page,
  browser,
}, info) => {
  const session = `E2E leave ${info.project.name}`;
  await openAsOwner(page, "/schedule/admin", "text=Signed in as");
  await page.request.post("/api/scheduling/admin/session/close");
  await page.reload();

  try {
    await page.getByLabel("What is this session?").fill(session);
    await page.getByRole("button", { name: "Open the queue" }).click();
    await expect(page.getByText(session)).toBeVisible();

    const visitorContext = await browser.newContext();
    const visitor = await visitorContext.newPage();
    await visitor.goto("/schedule");
    // Without texts: no number is asked for, and the page says why to stay.
    await visitor.getByLabel("Your name").fill("E2E Leaver");
    await expect(visitor.getByLabel("Mobile number")).toHaveCount(0);
    await expect(
      visitor.getByText(/keep this page open to see your place move/),
    ).toBeVisible();
    await visitor.getByRole("button", { name: "Join the queue" }).click();
    await expect(visitor.getByText("Position 1")).toBeVisible();

    await page.reload();
    await expect(page.getByText("1 waiting")).toBeVisible();

    await visitor.getByRole("button", { name: "Leave the queue" }).click();
    await expect(
      visitor.getByRole("button", { name: "Join the queue" }),
    ).toBeVisible();

    await page.reload();
    await expect(page.getByText("0 waiting")).toBeVisible();
    await visitorContext.close();
  } finally {
    await page.request.post("/api/scheduling/admin/session/close");
  }
});

/** A visitor in a browser of their own, on the page of an open queue. */
async function visit(browser: Browser, session: string) {
  const context = await browser.newContext();
  const page = await context.newPage();
  await page.goto("/schedule");
  await expect(page.getByText(session)).toBeVisible({ timeout: 15_000 });
  return page;
}

async function join(page: Page, name: string, phone?: string) {
  await page.getByLabel("Your name").fill(name);
  if (phone) {
    await page
      .getByRole("checkbox", { name: "Yes, text me about this appointment" })
      .check();
    await page.getByLabel("Mobile number").fill(phone);
  }
  await page.getByRole("button", { name: "Join the queue" }).click();
}

/** The bodies queued to a number since a moment, from the owner's own view. */
async function textsTo(owner: Page, e164: string) {
  const { upcoming, recent } = await (
    await owner.request.get("/api/scheduling/admin/messages")
  ).json();
  return [...upcoming, ...recent]
    .filter((message: { to: string }) => message.to === e164)
    .map((message: { body: string }) => message.body);
}

test("the person called sees it and is texted, and those waiting hear when it closes", async ({
  page,
  browser,
}, info) => {
  test.setTimeout(90_000);
  const lane = Math.max(0, engines.indexOf(info.project.name));
  // Numbers of this run alone, so the count below starts at nothing.
  const run = `${lane}${String(Date.now() % 100_000).padStart(5, "0")}`;
  const number = (last: number) => `202${lane + 4}${run.slice(1)}${last}`;
  const session = `E2E call ${info.project.name}`;
  await openAsOwner(page, "/schedule/admin", "text=Signed in as");
  await page.request.post("/api/scheduling/admin/session/close");
  await page.request.post("/api/scheduling/admin/session", {
    data: { name: session, hoursOpen: 8 },
  });

  try {
    const quiet = await visit(browser, session);
    await join(quiet, "E2E Quiet");
    await expect(quiet.getByText("Position 1")).toBeVisible();

    const texted = await visit(browser, session);
    await join(texted, "E2E Texted", number(1));
    await expect(texted.getByText("Position 2")).toBeVisible();
    await expect(texted.getByText("1 person ahead of you")).toBeVisible();

    const last = await visit(browser, session);
    await join(last, "E2E Last", number(2));
    await expect(last.getByText("Position 3")).toBeVisible();

    // Called, without texts: the page is the only place to learn it.
    await page.reload();
    const start = page.getByRole("button", { name: "Start" });
    await start.first().click();
    await expect(page.getByText(/with E2E Quiet now/)).toBeVisible();
    await expect(quiet.getByText("You are up now.")).toBeVisible({
      timeout: 20_000,
    });
    const upNow = (body: string) => body.includes("You're up now");
    expect((await textsTo(page, `+1${number(1)}`)).filter(upNow)).toEqual([]);

    // Called, with texts: that number and no other.
    await page.getByRole("button", { name: "Done" }).click();
    await expect(texted.getByText("You are next.")).toBeVisible({
      timeout: 20_000,
    });
    await expect(texted.getByText("Position 1")).toBeVisible();
    await start.first().click();
    await expect(texted.getByText("You are up now.")).toBeVisible({
      timeout: 20_000,
    });
    expect((await textsTo(page, `+1${number(1)}`)).filter(upNow)).toEqual([
      "aberaTech: You're up now with Neb Abera.",
    ]);
    expect((await textsTo(page, `+1${number(2)}`)).filter(upNow)).toEqual([]);

    // Closed with one person waiting.
    await page.getByRole("button", { name: "Close the queue" }).click();
    await expect(
      last.getByText("The queue closed before I reached you."),
    ).toBeVisible({ timeout: 20_000 });
    const closed = (body: string) => body.includes("closed the queue");
    expect((await textsTo(page, `+1${number(2)}`)).filter(closed)).toHaveLength(
      1,
    );
    expect((await textsTo(page, `+1${number(1)}`)).filter(closed)).toEqual([]);
  } finally {
    await page.request.post("/api/scheduling/admin/session/close");
  }
});

test("a full queue says so and takes no name", async ({
  page,
  browser,
}, info) => {
  const session = `E2E full ${info.project.name}`;
  await openAsOwner(page, "/schedule/admin", "text=Signed in as");
  await page.request.post("/api/scheduling/admin/session/close");
  await page.request.post("/api/scheduling/admin/session", {
    data: { name: session, hoursOpen: 1, defaultMinutes: 60 },
  });

  try {
    // Open on a second screen while the last place goes.
    const late = await visit(browser, session);

    // The hour holds one visit unless appointments already cover it. A
    // database that has lived a few hours has the bookings of earlier runs
    // in it, and on 2026-12-31 they covered the hour: the queue opened full,
    // and the click below waited on a button that was off until time ran out.
    const { queue } = await (
      await page.request.get("/api/scheduling/state?zone=UTC")
    ).json();
    if (queue.acceptingJoins) {
      const first = await visit(browser, session);
      await join(first, "E2E First");
      await expect(first.getByText("Position 1")).toBeVisible();
    }

    // The page may have learned that the queue is full by now, and then its
    // button is off. Forced, the click lands either way: the server refuses
    // the name, or the button takes none.
    await late.getByLabel("Your name").fill("E2E Late");
    await late
      .getByRole("button", { name: "Join the queue" })
      .click({ force: true });
    await expect(
      late.getByText(/The queue is full for today/).first(),
    ).toBeVisible({ timeout: 20_000 });
    await expect(
      late.getByRole("button", { name: "Join the queue" }),
    ).toBeDisabled({ timeout: 20_000 });

    const line = await (
      await page.request.get("/api/scheduling/admin/queue")
    ).json();
    expect(
      line.entries.map((entry: { displayName: string }) => entry.displayName),
    ).not.toContain("E2E Late");
  } finally {
    await page.request.post("/api/scheduling/admin/session/close");
  }
});

test("without a connection a join, a leave and a refresh each say so, and recover", async ({
  page,
  browser,
}, info) => {
  test.setTimeout(90_000);
  const session = `E2E offline ${info.project.name}`;
  await openAsOwner(page, "/schedule/admin", "text=Signed in as");
  await page.request.post("/api/scheduling/admin/session/close");
  await page.request.post("/api/scheduling/admin/session", {
    data: { name: session, hoursOpen: 8 },
  });

  try {
    const visitor = await visit(browser, session);
    const unreachable = visitor.getByText(/Could not reach the site/);

    await visitor.context().setOffline(true);
    await join(visitor, "E2E Offline");
    await expect(unreachable).toBeVisible();
    await expect(visitor.getByLabel("Your name")).toHaveValue("E2E Offline");

    await visitor.context().setOffline(false);
    await visitor.getByRole("button", { name: "Join the queue" }).click();
    await expect(visitor.getByText("Position 1")).toBeVisible();

    await visitor.context().setOffline(true);
    await visitor.getByRole("button", { name: "Leave the queue" }).click();
    await expect(unreachable).toBeVisible();
    await expect(visitor.getByText("Position 1")).toBeVisible();
    await expect(
      visitor.getByText(/Could not refresh the schedule/),
    ).toBeVisible({ timeout: 20_000 });

    await visitor.context().setOffline(false);
    await expect(
      visitor.getByText(/Could not refresh the schedule/),
    ).toHaveCount(0, { timeout: 20_000 });
    await visitor.getByRole("button", { name: "Leave the queue" }).click();
    await expect(
      visitor.getByRole("button", { name: "Join the queue" }),
    ).toBeVisible();
  } finally {
    await page.request.post("/api/scheduling/admin/session/close");
  }
});
