import { expect, test } from "@playwright/test";
import { openAsOwner, openFromBar } from "./owner-session";

// /pace as the owner, against the compose app and its fitness data: reach
// it from the app bar under Fitness, and read the scale's fixed marks and
// the formulas under it. Under `make e2e` the fitness API answers every
// caller as its owner (compose.yaml, Fitness__DevelopmentOwner), so the
// visitor's sign-in button is held by PacePanel.test.tsx instead.

const ready = 'svg[aria-label^="Running pace scale"]';

test("the owner reaches /pace from the app bar", async ({ page }) => {
  // The bar's owner menu reads the site sign-in, which the fitness API's
  // development owner does not set, so sign in the way the button does.
  await page.goto("/api/scheduling/admin/sign-in?returnUrl=/guides");
  await page.waitForURL("**/guides");
  await openFromBar(page, "Pace scale");
  await expect(page).toHaveURL(/\/pace$/);
  await expect(page.locator(ready)).toBeVisible();
});

test("the scale shows the anchors, records, and cars in both systems", async ({
  page,
}) => {
  await openAsOwner(page, "/pace", ready);
  const scale = page.locator(ready);
  await expect(scale.getByText("Marathon · 2:00:35 Kiptum")).toBeVisible();
  await expect(scale.getByText("2:51 /km · 4:36 /mi")).toBeVisible();
  await expect(scale.getByText("Highway · 100 km/h")).toBeVisible();
  await expect(scale.getByText("62 mph")).toBeVisible();
  await expect(
    page.getByText("min/km = 60 ÷ km/h. min/mile = min/km × 1.61."),
  ).toBeVisible();
});
