// @vitest-environment jsdom
/**
 * A contained button's label has to reach 4.5:1 on the button's own fill, in
 * both schemes. The theme draws the primary and secondary contained buttons
 * itself, with a gradient. The other four colors take the palette's fill and
 * its label color, the same pair a filled chip takes. On 2026-12-31 the
 * contained warning button, "Missed: clear" on a training item, measured
 * 3.59:1 in the dark scheme: white on rgb(170, 129, 9).
 */

import Button, { type ButtonProps } from "@mui/material/Button";
import { cleanup, render, screen } from "@testing-library/react";
import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { contrast } from "../../test/contrast";
import AppTheme from "../AppTheme";

const AA_NORMAL_TEXT = 4.5;

const SCHEME = "data-mui-color-scheme";

const colors = [
  "error",
  "info",
  "success",
  "warning",
] as const satisfies NonNullable<ButtonProps["color"]>[];

// One mount for every test. The first MUI mount in a worker compiles the
// theme, which takes about 4 s cold, so it is paid here.
beforeAll(() => {
  render(
    <AppTheme>
      {colors.map((color) => (
        <Button key={color} variant="contained" color={color}>
          {`${color} button`}
        </Button>
      ))}
    </AppTheme>,
  );
  getComputedStyle(screen.getByText("error button"));
}, 30_000);

afterAll(() => {
  cleanup();
  document.documentElement.removeAttribute(SCHEME);
});

describe("contained button contrast", () => {
  for (const scheme of ["light", "dark"] as const) {
    for (const color of colors) {
      it(`${scheme}: a contained ${color} button's label reaches ${AA_NORMAL_TEXT}:1 on its fill`, () => {
        document.documentElement.setAttribute(SCHEME, scheme);
        const button = screen.getByRole("button", { name: `${color} button` });
        const style = getComputedStyle(button);
        const ratio =
          Math.round(contrast(style.color, style.backgroundColor) * 100) / 100;
        expect(
          ratio,
          `${scheme} ${color}: ${style.color} on ${style.backgroundColor} = ${ratio}:1`,
        ).toBeGreaterThanOrEqual(AA_NORMAL_TEXT);
      });
    }
  }
});
