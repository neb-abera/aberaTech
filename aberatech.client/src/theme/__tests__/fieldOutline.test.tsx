// @vitest-environment jsdom
import { createTheme, ThemeProvider } from "@mui/material/styles";
import TextField from "@mui/material/TextField";
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { inputsCustomizations } from "../customizations/inputs";

// The line of an outlined field is MUI's own outline, which leaves a gap for
// a raised label. A line on the box runs through the label. The browser specs
// measure the gap. This holds the rule with and without CSS variables.
afterEach(cleanup);

describe("an outlined field's line", () => {
  for (const cssVariables of [true, false]) {
    it(`is drawn by the outline and never by the box, ${cssVariables ? "with" : "without"} CSS variables`, () => {
      render(
        <ThemeProvider
          theme={createTheme({
            cssVariables,
            components: inputsCustomizations,
          })}
        >
          <TextField label="Snooze" defaultValue="5" />
        </ThemeProvider>,
      );
      const box = screen
        .getByLabelText("Snooze")
        .closest(".MuiOutlinedInput-root") as HTMLElement;
      const outline = box.querySelector("fieldset") as HTMLElement;
      expect(getComputedStyle(box).borderTopWidth).toMatch(/^0(px)?$/);
      expect(getComputedStyle(outline).borderTopWidth).toBe("1px");
      expect(getComputedStyle(outline).borderTopStyle).toBe("solid");
    });
  }
});
