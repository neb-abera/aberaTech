import { expect, test } from "@playwright/test";

// A row short of three columns left a hole at the right, which reads as a card
// that failed to load. The rows are centered now.
//
// Measured on the cards themselves, in a viewport wide enough for three
// columns. A container that centers its contents proves nothing: the cards
// are what a reader sees sitting off to one side.

test.use({ viewport: { width: 1280, height: 900 } });

const guides = ["/transition", "/technical"];
const offTheSite = [
  "/rf-training",
  "/signal-processing",
  "/quantum-cryptography",
  "/planner",
  "/playbook",
];

test("a visitor is shown two guides and two projects, in the page and the footer", async ({
  page,
}) => {
  for (const path of ["/", "/guides", "/projects"]) {
    await page.goto(path);
    await expect(page.locator('footer a[href="/transition"]')).toBeVisible();
    for (const href of offTheSite) {
      await expect(page.locator(`a[href="${href}"]`), href).toHaveCount(0);
    }
  }

  await page.goto("/guides");
  for (const href of guides) {
    await expect(page.locator(`a[href="${href}"]`).first()).toContainText(
      /~(2 years|6 to 12 months)/,
    );
  }
  await page.goto("/projects");
  await expect(
    page.getByRole("link", { name: /Dates and countdowns.*The days between/ }),
  ).toBeVisible();
  await expect(
    page.getByRole("link", { name: /Facewoof.*A social app/ }),
  ).toBeVisible();
});

test("/guides: the short row of cards is centered in the page", async ({
  page,
}) => {
  await page.goto("/guides");

  // The card comes before the footer's link to the same page.
  const boxes = [];
  for (const href of guides) {
    const box = await page.locator(`a[href="${href}"]`).first().boundingBox();
    expect(box, `no card for ${href}`).not.toBeNull();
    boxes.push(box as { x: number; y: number; width: number; height: number });
  }

  const rows = new Map<number, typeof boxes>();
  for (const box of boxes) {
    const top = Math.round(box.y);
    rows.set(top, [...(rows.get(top) ?? []), box]);
  }
  // Measured against the title above the cards. Two cards share one row, and
  // a row is always centered on itself.
  const title = await page
    .getByRole("heading", { level: 1, name: "Guides" })
    .boundingBox();
  expect(title).not.toBeNull();
  const center = (title?.x ?? 0) + (title?.width ?? 0) / 2;

  for (const [top, row] of rows) {
    const rowLeft = Math.min(...row.map((box) => box.x));
    const rowRight = Math.max(...row.map((box) => box.x + box.width));
    expect(
      Math.abs((rowLeft + rowRight) / 2 - center),
      `the row at y=${top} spans ${rowLeft} to ${rowRight}, center ${center}`,
    ).toBeLessThanOrEqual(1);
  }
});
