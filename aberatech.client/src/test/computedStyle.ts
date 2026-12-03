/**
 * Helpers for tests that read computed styles.
 *
 * Since jsdom 31, getComputedStyle answers as a browser does. It resolves
 * `var(...)` to the color of the active scheme, converts viewport units to
 * pixels, and applies media queries against a fixed 1024 by 768 viewport.
 * jsdom 30 returned the declared text, so a test could compare a style with
 * the name of a theme variable. Now a test compares it with what that
 * variable resolves to, in each scheme.
 */

const SCHEME = "data-mui-color-scheme";

/** What a color value, such as `var(--template-palette-text-primary)`, computes to now. */
export function resolvedColor(value: string): string {
  const probe = document.createElement("span");
  probe.style.color = value;
  document.body.append(probe);
  const color = getComputedStyle(probe).color;
  probe.remove();
  return color;
}

/** Runs `read` with the light scheme selected. The dark scheme is the default. */
export function inLightScheme<T>(read: () => T): T {
  document.documentElement.setAttribute(SCHEME, "light");
  try {
    return read();
  } finally {
    document.documentElement.removeAttribute(SCHEME);
  }
}

/**
 * Query options for a control the page shows only below the `md` breakpoint.
 * jsdom's viewport is 1024 px wide and cannot be resized, so the stylesheet
 * computes `display: none` for such a control, and a role query skips it
 * unless told to include hidden elements. The e2e suite drives the same
 * controls on a phone viewport.
 */
export const phoneOnly = { hidden: true } as const;

/**
 * The value an element's rules declare for a property outside any media
 * query: what a phone gets, under this theme's min-width breakpoints. The
 * computed style cannot say, because jsdom's viewport is past `md`. The last
 * matching rule in source order wins, which holds for the single generated
 * class a styled element carries.
 */
export function declaredBelowBreakpoints(
  element: Element,
  property: string,
): string {
  let value = "";
  for (const sheet of Array.from(document.styleSheets)) {
    for (const rule of Array.from(sheet.cssRules)) {
      if (!("selectorText" in rule)) continue;
      const { selectorText, style } = rule as CSSStyleRule;
      let matches = false;
      try {
        matches = element.matches(selectorText);
      } catch {
        // A selector jsdom cannot match, such as one with a pseudo-element.
      }
      const declared = matches ? style.getPropertyValue(property) : "";
      if (declared) value = declared;
    }
  }
  return value;
}
