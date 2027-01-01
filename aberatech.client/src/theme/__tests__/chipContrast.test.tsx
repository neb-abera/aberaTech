// @vitest-environment jsdom
/**
 * A filled chip's label has to reach 4.5:1 on the chip's own fill, in both
 * schemes and in every color a chip takes. On 2026-12-31 the filled warning
 * chip measured 3.59:1 in the dark scheme: white on rgb(170, 129, 9), on
 * "Relearning: 0 of 2 days right" at /training and on "Muted" at /alerts.
 * The browser suite passed, because neither chip is on a page with an empty
 * database. This test needs no page: it mounts one chip of each color in the
 * real theme and measures what the stylesheet computes. Its first run also
 * found the filled info chip, which no page draws, at 2.37:1 in the light
 * scheme and 2.67:1 in the dark scheme.
 */

import Chip, { type ChipProps } from "@mui/material/Chip";
import { cleanup, render, screen } from "@testing-library/react";
import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { contrast } from "../../test/contrast";
import AppTheme from "../AppTheme";

const AA_NORMAL_TEXT = 4.5;

const SCHEME = "data-mui-color-scheme";

const colors = [
  "default",
  "primary",
  "secondary",
  "error",
  "info",
  "success",
  "warning",
] as const satisfies NonNullable<ChipProps["color"]>[];

// One mount for every test. The first MUI mount in a worker compiles the
// theme, which takes about 4 s cold, so it is paid here.
beforeAll(() => {
  render(
    <AppTheme>
      {colors.map((color) => (
        <Chip key={color} color={color} label={`${color} chip`} />
      ))}
    </AppTheme>,
  );
  getComputedStyle(screen.getByText("default chip"));
}, 30_000);

afterAll(() => {
  cleanup();
  document.documentElement.removeAttribute(SCHEME);
});

describe("filled chip contrast", () => {
  for (const scheme of ["light", "dark"] as const) {
    for (const color of colors) {
      it(`${scheme}: a filled ${color} chip's label reaches ${AA_NORMAL_TEXT}:1 on its fill`, () => {
        document.documentElement.setAttribute(SCHEME, scheme);
        const label = screen.getByText(`${color} chip`);
        const chip = label.closest(".MuiChip-root");
        if (!chip) throw new Error(`no chip around the ${color} label`);
        const text = getComputedStyle(label).color;
        const fill = getComputedStyle(chip).backgroundColor;
        const ratio = Math.round(contrast(text, fill) * 100) / 100;
        expect(
          ratio,
          `${scheme} ${color}: ${text} on ${fill} = ${ratio}:1`,
        ).toBeGreaterThanOrEqual(AA_NORMAL_TEXT);
      });
    }
  }
});
