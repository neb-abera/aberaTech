import { readFile } from "node:fs/promises";
import { expect, test } from "@playwright/test";
import { openAsOwner } from "./owner-session";

// The Evoke plan as the owner, the last section of the /fitness Training tab,
// against the compose app and its Notion in memory (FakeNotion.cs, made up
// in the shape of production's plan: 749 workouts over weeks 1 to 41, with
// 14 and 29 empty, 99 notes): open it from the tab, move between weeks,
// open a workout and a note, and download a note's attachment and the
// plan's archive with their own names.

const ready = 'nav[aria-label="Weeks"]';
const home = "/fitness?tab=training&open=evoke";
const guide =
  "Sample guide: aerobic base training for new runners, with a primer";
const analysis = "Sample analysis: how the three training blocks build";

test("the Evoke plan starts collapsed on the Training tab, and opens from its heading", async ({
  page,
}) => {
  await openAsOwner(page, home, ready);
  await page.goto("/fitness");
  await page.getByRole("tab", { name: "Training" }).click();
  // The Training tab holds several sections, so each starts collapsed.
  const section = page.getByRole("button", { name: "Evoke plan" });
  await expect(section).toHaveAttribute("aria-expanded", "false");
  await section.click();
  await expect(page.locator(ready)).toBeVisible();
});

test("the owner reads a week, moves to the next, and downloads files", async ({
  page,
}) => {
  await openAsOwner(page, home, ready);
  await expect(
    page.getByText(
      "41 weeks, 749 workouts and 99 notes. Week 1 starts 2 Nov 2026.",
    ),
  ).toBeVisible();
  await page.goto(`${home}&week=1`);
  const week = page.getByRole("region", { name: "Week 1" });

  await expect(
    week.getByRole("heading", { name: "Week 1 of 41" }),
  ).toBeVisible();
  // Minutes and TSS for the week, then minutes by sport.
  await expect(
    week.getByText(/^\d+ h( \d+ min)?, [\d.]+ TSS\. /),
  ).toBeVisible();
  const monday = week.getByRole("region", { name: "Mon 2 Nov 2026" });
  await expect(monday.getByText("Aerobic base run")).toBeVisible();

  await monday.getByText("Aerobic base run").click();
  await expect(monday.getByText("Nose breathe the whole run.")).toBeVisible();
  await expect(
    monday.getByRole("link", { name: "https://example.com/maf" }),
  ).toHaveAttribute("target", "_blank");

  await monday.getByText("Read before you start", { exact: true }).click();
  const [intro] = await Promise.all([
    page.waitForEvent("download"),
    monday
      .getByRole("link", { name: "Download Read before you start.pdf" })
      .click(),
  ]);
  // WebKit writes a download's spaces as underscores.
  expect(intro.suggestedFilename()).toMatch(
    /^Read[ _]before[ _]you[ _]start\.pdf$/,
  );
  expect(await readFile(await intro.path(), "utf8")).toMatch(/^%PDF-1\.4/);

  await page.getByRole("button", { name: "Next week" }).click();
  await expect(page).toHaveURL(/\?tab=training&week=2$/);
  const second = page.getByRole("region", { name: "Week 2" });
  await expect(second.getByText("Block 1. Block 1 Week 2 Notes")).toBeVisible();
  await second.getByText("Heart rate drift test").click();
  await expect(second.getByText("Active: 1:00:00 at 3-4 RPE")).toBeVisible();

  // Weeks 14 and 29 hold no rows. They keep their place and say so.
  const weeks = page.getByRole("navigation", { name: "Weeks" });
  await weeks.getByRole("button", { name: "Week 14", exact: true }).click();
  await expect(
    page
      .getByRole("region", { name: "Week 14" })
      .getByText("Nothing is planned this week."),
  ).toBeVisible();
  await weeks.getByRole("button", { name: "Week 41", exact: true }).click();
  await expect(page.getByRole("region", { name: "Week 41" })).toBeVisible();
  await expect(page.getByRole("button", { name: "Next week" })).toBeDisabled();

  // A refresh closes the section and keeps the week.
  await page.reload();
  const section = page.getByRole("button", { name: "Evoke plan" });
  await expect(section).toHaveAttribute("aria-expanded", "false");
  await section.click();
  await expect(page.getByRole("region", { name: "Week 41" })).toBeVisible();
  await page.getByRole("button", { name: "Week 1", exact: true }).click();
  await expect(page.getByRole("region", { name: "Week 1" })).toBeVisible();

  const about = page.getByRole("region", { name: "About the plan" });
  const [archive] = await Promise.all([
    page.waitForEvent("download"),
    about
      .getByRole("link", {
        name: "Download Sample structured workouts, 41 weeks.zip",
      })
      .click(),
  ]);
  expect(archive.suggestedFilename()).toMatch(
    /^Sample[ _]structured[ _]workouts,[ _]41[ _]weeks\.zip$/,
  );
  await expect(
    about.getByRole("link", { name: "Download Block 3 introduction" }),
  ).toBeVisible();
  await about.getByText("About the plan", { exact: true }).last().click();
  await expect(about.locator(".MuiAccordionDetails-root p")).toHaveCount(4);
});

test("the owner opens a page the plan links in place", async ({ page }) => {
  await openAsOwner(page, home, ready);
  const related = page.getByRole("region", { name: "Related pages" });
  await related.getByRole("button", { name: guide }).click();
  // Production's guide holds two callouts and two tables.
  await expect(related.getByRole("table")).toHaveCount(2);
  await expect(page).toHaveURL(/\?tab=training$/);
  await expect(page.locator(ready)).toBeVisible();

  await related.getByRole("button", { name: analysis }).click();
  await expect(
    related.getByRole("heading", { name: "Progression" }),
  ).toBeVisible();
  await expect(related.getByRole("table")).toHaveCount(5);
  await related.getByRole("button", { name: guide }).click();
  await expect(related.getByRole("table")).toHaveCount(3);
});
