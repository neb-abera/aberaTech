import { expect, test } from "@playwright/test";
import { openAsOwner, openFromBar } from "./owner-session";

// /marksmanship as the owner, against the compose app and its Notion in
// memory (FakeNotion.cs, made up in the shape of production's plan): reach
// it from the app bar, read the training log of five sessions with its
// numbers, and read the plan of ten tables below it.

const ready = 'table[aria-labelledby^="log-"]';
const title = "President's Hundred pistol plan, Camp Perry 2028";

test("the owner reaches /marksmanship from the app bar", async ({ page }) => {
  await openAsOwner(page, "/marksmanship", ready);
  await page.goto("/guides");
  await openFromBar(page, "Marksmanship");
  await expect(page).toHaveURL(/\/marksmanship$/);
  await expect(page.locator(ready)).toBeVisible();
});

test("the owner reads the training log and the plan", async ({ page }) => {
  await openAsOwner(page, "/marksmanship", ready);
  const log = page.getByRole("table", { name: "Pistol training log" });

  await expect(
    log.getByRole("columnheader", { name: "Slow fire" }),
  ).toBeVisible();
  // A header row and five sessions, the undated one last.
  await expect(log.getByRole("row")).toHaveCount(6);
  await expect(log.getByRole("row").last()).toContainText("EIC match");
  const row = log.getByRole("row", { name: /Baseline President's course/ });
  await expect(row.getByRole("cell", { name: "2026-11-21" })).toBeVisible();
  await expect(
    row.getByRole("cell", { name: "150", exact: true }),
  ).toBeVisible();
  await expect(
    row.getByRole("cell", { name: "315", exact: true }),
  ).toBeVisible();
  await expect(row.getByText("Slow fire lost the most.")).toBeVisible();

  const plan = page.getByRole("article", { name: "Plan" });
  await expect(
    plan.getByRole("heading", { name: title, exact: true }),
  ).toBeVisible();
  await expect(
    plan.getByRole("heading", { name: "Bottom line", exact: true }),
  ).toBeVisible();
  await expect(plan.getByRole("table")).toHaveCount(10);

  await expect(
    plan.getByRole("link", {
      name: `Open ${title} in Notion`,
    }),
  ).toHaveAttribute(
    "href",
    "https://www.notion.so/0000a3c0000000000000000000000000",
  );
  await expect(
    page.getByRole("link", { name: "Open Pistol training log in Notion" }),
  ).toHaveAttribute("href", /^https:\/\/www\.notion\.so\/[0-9a-f]{32}$/);
});
