import { expect, type Locator, type Page, test } from "@playwright/test";
import { settle } from "./form-controls";
import { openAsOwner } from "./owner-session";

// A filled field raises its label onto the top line of its box. Until
// 2027-01-01 the line ran through the label's feet, and the focus ring ran
// through its words, on every outlined field of the site. The line now stops
// on both sides of the label. Every raised label is measured against its gap,
// and one text field and one select are compared as painted, at rest and
// selected.

const PHONE = { width: 402, height: 874 };

/** brand[400], the line of a selected field. */
const SELECTED_BLUE = "rgb(2, 122, 242)";

test.use({ viewport: PHONE });

/** Each raised label on the page, with how far it sits outside its gap. */
function raisedLabels(page: Page) {
  return page
    .locator(".MuiFormControl-root:visible")
    .filter({
      has: page.locator(".MuiInputLabel-outlined.MuiInputLabel-shrink"),
    })
    .evaluateAll((fields) =>
      fields.map((field) => {
        const label = field.querySelector(".MuiInputLabel-root") as HTMLElement;
        const box = field.querySelector(
          ".MuiOutlinedInput-root",
        ) as HTMLElement;
        const gap = (
          field.querySelector("legend") as HTMLElement
        ).getBoundingClientRect();
        const text = label.getBoundingClientRect();
        const drawn = getComputedStyle(box);
        return {
          name: label.textContent,
          outside: Math.max(gap.left - text.left, text.right - gap.right),
          ownLine: Number.parseFloat(drawn.borderTopWidth),
          ownRing: drawn.outlineStyle,
        };
      }),
    );
}

/**
 * Whether the label's own area is painted the same with the line and ring as
 * without them. The label's words are hidden for both pictures.
 */
async function clearOfTheLine(page: Page, field: Locator) {
  const label = field.locator(".MuiInputLabel-root");
  const paint = async (line: boolean) => {
    await field.evaluate((el, drawn) => {
      const part = (name: string) => el.querySelector(name) as HTMLElement;
      part(".MuiInputLabel-root").style.visibility = "hidden";
      const box = part(".MuiOutlinedInput-root");
      const outline = part(".MuiOutlinedInput-notchedOutline");
      for (const [property, off] of [
        ["border-color", "transparent"],
        ["outline-color", "transparent"],
      ]) {
        for (const one of [box, outline]) {
          one.style.setProperty("transition", "none");
          if (drawn) one.style.removeProperty(property);
          else one.style.setProperty(property, off, "important");
        }
      }
    }, line);
    const clip = await label.boundingBox();
    expect(clip).not.toBeNull();
    return page.screenshot({
      clip: clip as NonNullable<typeof clip>,
      animations: "disabled",
      caret: "hide",
    });
  };
  const same = (await paint(true)).equals(await paint(false));
  await field.evaluate((el) => {
    for (const one of el.querySelectorAll<HTMLElement>("[style]"))
      for (const name of [
        "visibility",
        "border-color",
        "outline-color",
        "transition",
      ])
        one.style.removeProperty(name);
  });
  return same;
}

for (const scheme of ["dark", "light"] as const) {
  test(`${scheme}: no line or ring runs through a raised label`, async ({
    page,
  }) => {
    await page.addInitScript((mode) => {
      localStorage.setItem("mui-mode", mode);
    }, scheme);
    await openAsOwner(
      page,
      "/alerts",
      'button:has-text("Test: ring until stopped")',
    );
    await settle(page);
    await expect(page.locator("html")).toHaveAttribute(
      "data-mui-color-scheme",
      scheme,
    );

    const labels = await raisedLabels(page);
    console.log(`${scheme}: ${labels.map((one) => one.name).join(", ")}`);
    expect(labels.length).toBeGreaterThan(0);
    expect(
      labels.filter(
        (one) => one.outside > 0 || one.ownLine > 0 || one.ownRing !== "none",
      ),
    ).toEqual([]);

    const raised = page.locator(".MuiFormControl-root:visible").filter({
      has: page.locator(".MuiInputLabel-outlined.MuiInputLabel-shrink"),
    });
    for (const [kind, control] of [
      ["Snooze in minutes", "input"],
      ["Alarm sound", "select"],
    ]) {
      const field = raised.filter({ hasText: kind }).first();
      await field.scrollIntoViewIfNeeded();
      await expect
        .poll(() => clearOfTheLine(page, field), {
          message: `${kind} at rest`,
          timeout: 5_000,
        })
        .toBe(true);
      await field.locator(control).first().focus();
      await expect(field.locator(".MuiOutlinedInput-root")).toHaveClass(
        /Mui-focused/,
      );
      await expect
        .poll(() => clearOfTheLine(page, field), {
          message: `${kind} selected`,
          timeout: 5_000,
        })
        .toBe(true);
      // A tap on a phone leaves the field hovered, and so does a mouse at
      // rest on it. On 2027-01-01 the dark scheme's hover gray won over the
      // selected blue there.
      const line = () =>
        field
          .locator("fieldset")
          .evaluate((el) => getComputedStyle(el).borderTopColor);
      await page.mouse.move(0, 0);
      await expect
        .poll(line, { message: `${kind} selected, no pointer` })
        .toBe(SELECTED_BLUE);
      await field.locator(".MuiOutlinedInput-root").hover();
      await page.waitForTimeout(300);
      expect(await line(), `${kind} selected, under the pointer`).toBe(
        SELECTED_BLUE,
      );
    }
  });
}
