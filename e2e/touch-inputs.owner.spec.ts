import { expect, test } from "@playwright/test";
import {
  appRoutes,
  type Control,
  controlsOfEveryTab,
  settle,
} from "./form-controls";
import { openAsOwner } from "./owner-session";

// iOS zooms the page when a field with text under 16 px takes focus, and
// leaves it zoomed. On 2026-11-27 a tap on the Every field of /alerts did
// that on Neb's iPhone: the page stayed zoomed with its right edge cut off.
// Every engine on iOS is WebKit, Firefox included. The theme's body text is
// 14 px, and every field took it.
//
// This spec opens every page the app serves at a phone's width, signed in
// as the owner, and reads the computed font size of each input, select,
// and text area, as opened and under each tab. All three engines run it:
// the rule is CSS, and each engine computes its own.

const PHONE = { width: 375, height: 812 };

/** Below this, iOS zooms on focus. */
const NO_ZOOM = 16;

const routes = await appRoutes();

test.use({ viewport: PHONE });

for (const route of routes) {
  test(`${route}: every field is at least ${NO_ZOOM} px at a phone's width and inside the page`, async ({
    page,
    browserName,
  }) => {
    await openAsOwner(
      page,
      "/alerts",
      'button:has-text("Test: ring until stopped")',
    );
    await page.goto(route);
    await settle(page);
    const sideways = await page.evaluate(
      () =>
        document.documentElement.scrollWidth -
        document.documentElement.clientWidth,
    );

    const found = await controlsOfEveryTab(page);

    const row = (control: Control) =>
      `${browserName} ${route} ${control.where}: ${control.name} = ${control.fontSize}px, box ${control.left} to ${control.right}`;
    console.log(
      found.length === 0
        ? `${browserName} ${route}: no field`
        : found.map(row).join("\n"),
    );
    expect(
      found.filter((control) => control.fontSize < NO_ZOOM).map(row),
    ).toEqual([]);
    // A larger font must not push a field past the screen's edge.
    expect(
      found
        .filter(
          (control) => control.left < -0.5 || control.right > PHONE.width + 0.5,
        )
        .map(row),
    ).toEqual([]);
    expect(sideways, "the page scrolls sideways").toBeLessThanOrEqual(0);
  });
}
