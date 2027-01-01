// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import SiteTheme from "../../../../test/SiteTheme";
import { rollingSums } from "../charts";
import EnduranceTrend from "../EnduranceTrend";

afterEach(cleanup);

/** 28 days: 85 min in the last seven, 210 in the seven before, 400 in all. */
const minutes: Record<number, number> = {
  0: 45,
  3: 40,
  8: 70,
  10: 70,
  12: 70,
  20: 105,
};
const days = Array.from({ length: 28 }, (_, i) => {
  const back = 27 - i;
  const date = new Date(Date.UTC(2026, 8, 9 - back));
  return {
    date: date.toISOString().slice(0, 10),
    minutes: minutes[back] ?? 0,
  };
});

describe("EnduranceTrend", () => {
  it("leads with rolling windows and offers calendar weeks", () => {
    render(
      <EnduranceTrend
        days={days}
        weeks={[
          { weekStart: "2026-08-31", minutes: 210 },
          { weekStart: "2026-09-07", minutes: 85 },
        ]}
      />,
      { wrapper: SiteTheme },
    );

    expect(
      screen
        .getByRole("button", { name: "Rolling" })
        .getAttribute("aria-pressed"),
    ).toBe("true");
    const headline = screen.getByText(/28-day average/).textContent;
    expect(headline).toContain("last 7 days 85 min, 7 before 210 min");
    expect(headline).toContain("28-day average 100 min a week");
    // He set no minutes target, so none is drawn (2026-12-29).
    expect(document.body.textContent).not.toMatch(/plan/i);
    expect(screen.getByRole("img", { name: /Rolling seven-day/ })).toBeTruthy();

    fireEvent.click(screen.getByRole("button", { name: "By week" }));
    expect(screen.getByRole("img", { name: /Weekly endurance/ })).toBeTruthy();
    expect(screen.queryByText(/28-day average/)).toBeNull();
  });

  it("sums only full windows", () => {
    const sums = rollingSums(
      [1, 2, 3, 4].map((m, i) => ({ date: `d${i}`, minutes: m })),
      3,
    );
    expect(sums).toEqual([null, null, 6, 9]);
  });
});
