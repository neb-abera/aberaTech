/**
 * Caption colors have to be readable in both schemes. On 2026-09-22 a design
 * audit measured the light scheme's `text.disabled` at 2.67:1 on the page
 * background: footer column headings, guide-card path labels, the copyright
 * line and PageShell's note were all below the 4.5:1 WCAG AA needs for text
 * under 18.66px. Dark measured 5.31:1 and was fine. This holds both.
 *
 * A toggle button's words are held too, unpicked and picked. On 2026-11-25
 * the picked one measured 4.26:1 in the dark scheme and the unpicked one
 * 4.45:1 in the light scheme, on the wash at the top of the page.
 */

import { createTheme } from "@mui/material/styles";
import { describe, expect, it } from "vitest";
import { contrast, flatten, parse } from "../../test/contrast";
import { glow } from "../canvasBackground";
import { toggleText } from "../customizations/inputs";
import { colorSchemes } from "../themePrimitives";

// The resolved palette, not the tokens. A role the tokens leave out still
// reaches the page as MUI's own default, and text.disabled was exactly that,
// so each scheme is resolved through createTheme before it is measured.
const resolved = {
  light: createTheme({
    palette: { mode: "light", ...colorSchemes.light.palette },
  }).palette,
  dark: createTheme({ palette: { mode: "dark", ...colorSchemes.dark.palette } })
    .palette,
};

const AA_NORMAL_TEXT = 4.5;

describe("scheme contrast", () => {
  for (const scheme of ["light", "dark"] as const) {
    const palette = resolved[scheme];
    const surfaces = {
      "background.default": palette.background.default,
      "background.paper": palette.background.paper,
    };
    for (const [role, color] of Object.entries({
      primary: palette.text.primary,
      secondary: palette.text.secondary,
      disabled: palette.text.disabled,
    })) {
      for (const [surface, background] of Object.entries(surfaces)) {
        it(`${scheme}: text.${role} on ${surface} meets WCAG AA`, () => {
          expect(
            contrast(color as string, background as string),
          ).toBeGreaterThanOrEqual(AA_NORMAL_TEXT);
        });
      }
    }
  }
});

// An accent's main shade is a line's color. As small words on 2026-12-31 the
// light scheme's warning.main measured 2.72 to 1, success.main 2.36 to 1 and
// primary.main 4.04 to 1, and the dark scheme's error.light 3.21 to 1.
// accentText is the shade of each accent that words are written in. A line
// that a word names takes the same shade, and a line needs 3 to 1.
describe("accent text contrast", () => {
  for (const scheme of ["light", "dark"] as const) {
    const palette = resolved[scheme];
    for (const accent of ["primary", "success", "warning", "error"] as const) {
      for (const surface of ["default", "paper"] as const) {
        it(`${scheme}: accentText.${accent} on background.${surface} meets WCAG AA`, () => {
          expect(
            contrast(palette.accentText[accent], palette.background[surface]),
          ).toBeGreaterThanOrEqual(AA_NORMAL_TEXT);
        });
      }
    }
  }
});

/** One opaque color over another, as `rgba(r, g, b, 1)`. */
const over = (fg: string, bg: string) => {
  const [r, g, b] = flatten(fg, bg).map((channel) => Math.round(channel * 255));
  return `rgba(${r}, ${g}, ${b}, 1)`;
};

/** The same color at another opacity. */
const faded = (color: string, opacity: number) => {
  const [r, g, b] = parse(color).map((channel) => Math.round(channel * 255));
  return `rgba(${r}, ${g}, ${b}, ${opacity})`;
};

describe("toggle button contrast", () => {
  for (const scheme of ["light", "dark"] as const) {
    const palette = resolved[scheme];
    // A toggle sits on the page, on a card, or on the wash at the page's top.
    const surfaces = {
      "background.default": palette.background.default,
      "background.paper": palette.background.paper,
      "the top wash": glow[scheme],
    };
    for (const [surface, background] of Object.entries(surfaces)) {
      it(`${scheme}: an unpicked toggle on ${surface} meets WCAG AA`, () => {
        expect(
          contrast(palette.text[toggleText.unpicked], background),
        ).toBeGreaterThanOrEqual(AA_NORMAL_TEXT);
      });

      it(`${scheme}: a picked toggle on its fill on ${surface} meets WCAG AA`, () => {
        // MUI fills the picked one with the primary text color at the
        // scheme's selected opacity.
        const fill = over(
          faded(palette.text.primary, palette.action.selectedOpacity),
          background,
        );
        expect(
          contrast(palette.text[toggleText.picked], fill),
        ).toBeGreaterThanOrEqual(AA_NORMAL_TEXT);
      });
    }
  }
});
