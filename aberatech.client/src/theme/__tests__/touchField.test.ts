/**
 * A field's text is at least 16 px on a touch screen and in a narrow
 * window, so iOS does not zoom the page when the field takes focus. The
 * browser suite reads the computed size on every page
 * (e2e/touch-inputs.owner.spec.ts). This holds the rule itself, and that
 * the page never stops a pinch zoom to get the same effect.
 */

import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";
import { inputsCustomizations, touchField } from "../customizations/inputs";

describe("field text on a touch screen", () => {
  it("covers a coarse pointer at any width and any window under 600 px", () => {
    expect(touchField.query).toBe(
      "@media (pointer: coarse), (max-width: 599.95px)",
    );
  });

  it("is never under 16 px, whatever the root font size", () => {
    expect(touchField.fontSize).toBe("max(1rem, 16px)");
  });

  it("is set on the base every text field, select, and text area is built on", () => {
    const root = inputsCustomizations.MuiInputBase?.styleOverrides?.root;
    expect(root).toMatchObject({
      [touchField.query]: { fontSize: touchField.fontSize },
    });
  });

  it("leaves pinch zoom alone: the viewport tag limits nothing", () => {
    const html = readFileSync(
      new URL("../../../index.html", import.meta.url),
      "utf8",
    );
    const viewport = /<meta\s+name="viewport"\s+content="([^"]*)"/.exec(html);
    expect(viewport?.[1]).toBe("width=device-width, initial-scale=1.0");
  });
});
