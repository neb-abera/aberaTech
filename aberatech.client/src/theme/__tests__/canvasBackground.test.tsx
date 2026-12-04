// @vitest-environment jsdom
/**
 * The blue glow is the canvas background, not a box inside the page, and the
 * canvas color is the glow color, so pulling the page past the top shows
 * blue. The page ends in the page color, with no band at the bottom. On 2026-09-22 that gap was a near-black band above a blue page, and
 * on 2026-09-24 it was black again with the glow cut into a bar across the
 * page. e2e/canvas.spec.ts proves the pixels; this locks in the styles that
 * produce them.
 */

import CssBaseline from "@mui/material/CssBaseline";
import { act, cleanup, render } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { inLightScheme, resolvedColor } from "../../test/computedStyle";
import AppTheme from "../AppTheme";

afterEach(() => {
  cleanup();
  Object.defineProperty(window, "scrollY", { value: 0, configurable: true });
});

function scrollTo(y: number) {
  Object.defineProperty(window, "scrollY", { value: y, configurable: true });
  act(() => {
    window.dispatchEvent(new Event("scroll"));
  });
}

// jsdom sometimes reports the hsl colors as rgb.
const dark = /hsl\(210, 100%, 10%\)|rgb\(0, 2[56], 51\)/;
const light = /hsl\(210, 100%, 94%\)|rgb\(224, 240, 255\)/;

function mount() {
  render(
    <AppTheme>
      <CssBaseline enableColorScheme />
    </AppTheme>,
  );
}

function root() {
  return getComputedStyle(document.documentElement);
}

/** The page color of the active scheme, as jsdom computes the variable. */
function pageColor() {
  return resolvedColor("var(--template-palette-background-default)");
}

describe("canvas background", () => {
  it("fills the canvas with the glow color, so the gap past either end is blue", () => {
    mount();

    expect(root().backgroundColor).toMatch(dark);
  });

  it("starts the wash on the glow color and ends it on the page color", () => {
    mount();

    const page = pageColor();
    const image = root().backgroundImage;
    // The bloom is the first layer, the wash under it. The wash is opaque:
    // the canvas color shows only in the gap past the page's edges. The
    // computed value drops `ellipse`, the default shape for two radii.
    expect(image.startsWith("radial-gradient(80% 325px at 50% -130px,")).toBe(
      true,
    );
    const wash = image.slice(image.indexOf("linear-gradient("));
    expect(wash.slice("linear-gradient(".length)).toMatch(dark);
    expect(wash.endsWith(`, ${page} 96px)`)).toBe(true);
  });

  it("paints the canvas in the page color once the page has scrolled, and the glow at the top", () => {
    mount();
    const page = pageColor();

    scrollTo(400);
    expect(document.documentElement.hasAttribute("data-scrolled")).toBe(true);
    expect(root().backgroundColor).toBe(page);

    scrollTo(0);
    expect(document.documentElement.hasAttribute("data-scrolled")).toBe(false);
    expect(root().backgroundColor).toMatch(dark);
  });

  it("keeps the page color past the bottom in the light scheme too", () => {
    mount();
    const dark = pageColor();
    scrollTo(400);
    const [color, page] = inLightScheme(() => [
      root().backgroundColor,
      pageColor(),
    ]);

    expect(color).toBe(page);
    expect(page).not.toBe(dark);
  });

  it("leaves the body transparent so it does not cover the glow", () => {
    mount();

    expect(getComputedStyle(document.body).backgroundColor).toBe(
      "rgba(0, 0, 0, 0)",
    );
  });

  it("switches the glow with the color scheme", () => {
    mount();

    const dim = root().backgroundImage;
    document.documentElement.setAttribute("data-mui-color-scheme", "light");
    const lit = root().backgroundImage;
    const litColour = root().backgroundColor;
    document.documentElement.removeAttribute("data-mui-color-scheme");

    expect(dim).toMatch(dark);
    expect(lit).toMatch(light);
    expect(litColour).toMatch(light);
  });
});
