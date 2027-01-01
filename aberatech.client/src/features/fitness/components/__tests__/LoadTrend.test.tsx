// @vitest-environment jsdom
import { createTheme, ThemeProvider } from "@mui/material/styles";
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { contrast } from "../../../../test/contrast";
import { colorSchemes } from "../../../../theme/themePrimitives";
import type { Durability } from "../../core/api";
import LoadTrend from "../LoadTrend";

afterEach(cleanup);

// 28 consecutive days, as the API returns them: one entry per date, which
// the chart uses as its key.
const days = Array.from({ length: 28 }, (_, i) => ({
  date: new Date(Date.UTC(2026, 7, 11 + i)).toISOString().slice(0, 10),
  load: i % 7 === 6 ? 0 : 1 + (i % 3) * 0.5,
  impact: i % 7 !== 6,
}));

const durability: Durability = {
  acuteLoad: 10.5,
  chronicLoad: 7.9,
  acwr: 1.33,
  monotony: 1.4,
  weeklyStrain: 14.7,
  impactStreakDays: 4,
  restDaysLast7: 1,
  daysOfLog: 60,
  days,
  steps: [
    {
      label: "Acute:chronic ratio",
      expression: "10.5 ÷ 7.9",
      value: "1.33 (safe band 0.8–1.3)",
      citationId: "gabbett-workload",
    },
  ],
};

describe("LoadTrend", () => {
  it("shows the ratio, monotony, and streak with their verdicts", () => {
    render(<LoadTrend durability={durability} />);

    expect(screen.getByText("1.33")).toBeTruthy();
    expect(screen.getByText(/10\.5 against 7\.9, ramping/)).toBeTruthy();
    expect(screen.getByText("1.4")).toBeTruthy();
    expect(screen.getByText("4")).toBeTruthy();
    expect(screen.getByText(/rest days in the last 7: 1/)).toBeTruthy();
    expect(
      screen.getByRole("img", { name: /daily training load/i }),
    ).toBeTruthy();
  });

  it("says when the ratio has no four weeks to stand on", () => {
    render(
      <LoadTrend durability={{ ...durability, acwr: null, daysOfLog: 10 }} />,
    );

    expect(screen.getByText(/needs 4 weeks of log/)).toBeTruthy();
  });

  // The verdict is 12 px. On 2026-12-31 "spike" was the dark scheme's
  // error.light and measured 3.21 to 1 on the dark page, under the 4.5 to 1
  // that WCAG 2.2 asks of small text. An accent's main shade is a line's
  // color: on the light page success.main measured 2.36 to 1 and
  // warning.main 2.72 to 1.
  it.each([
    [1.0, "in the safe band"],
    [1.4, "ramping"],
    [0.5, "well below your usual"],
    [1.6, "spike"],
  ] as const)(
    "writes a ratio of %s (%s) at 4.5 to 1 or more on the page and on a card, light and dark",
    (acwr, label) => {
      for (const mode of ["light", "dark"] as const) {
        const theme = createTheme({
          palette: { mode, ...colorSchemes[mode].palette },
        });
        render(
          <ThemeProvider theme={theme}>
            <LoadTrend durability={{ ...durability, acwr }} />
          </ThemeProvider>,
        );
        const ink = getComputedStyle(
          screen.getByText(new RegExp(`, ${label}$`)),
        ).color;
        for (const surface of ["default", "paper"] as const) {
          expect(
            contrast(ink, theme.palette.background[surface]),
            `${mode} scheme, "${label}" on background.${surface}`,
          ).toBeGreaterThanOrEqual(4.5);
        }
        cleanup();
      }
    },
  );
});
