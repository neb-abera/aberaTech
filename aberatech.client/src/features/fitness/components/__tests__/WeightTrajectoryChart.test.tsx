import { describe, expect, it } from "vitest";
import {
  labelRows,
  lastDay,
  monthTicks,
  weightTicks,
} from "../WeightTrajectoryChart";

describe("labelRows", () => {
  it("keeps labels that fit on one row and moves a colliding one down", () => {
    expect(labelRows([50, 200], [80, 80], 0, 300)).toEqual([
      { x: 50, row: 0 },
      { x: 200, row: 0 },
    ]);
    expect(labelRows([100, 120, 140], [80, 80, 80], 0, 300)).toEqual([
      { x: 100, row: 0 },
      { x: 120, row: 1 },
      { x: 140, row: 2 },
    ]);
  });

  it("holds a label inside the plot", () => {
    expect(labelRows([5, 298], [80, 80], 0, 300)).toEqual([
      { x: 40, row: 0 },
      { x: 260, row: 0 },
    ]);
  });
});

describe("weightTicks", () => {
  it("steps in whole kilograms above the goal and never crowds it", () => {
    expect(weightTicks(68, 78.7)).toEqual([70, 72, 74, 76, 78]);
    expect(weightTicks(72, 75)).toEqual([73, 74, 75]);
    expect(weightTicks(68, 100)).toEqual([70, 75, 80, 85, 90, 95, 100]);
  });
});

describe("lastDay", () => {
  it("shows the whole range, and cuts one that would squeeze the paths", () => {
    expect(lastDay(100, [150, 175], 270)).toBe(270);
    expect(lastDay(100, [150, 175], 3000)).toBe(100 + 75 * 2.5);
    expect(lastDay(100, [150, 175], null)).toBe(175);
  });

  it("keeps a week in view when there is nowhere to go", () => {
    expect(lastDay(100, [], null)).toBe(107);
  });
});

describe("monthTicks", () => {
  const day = (iso: string) => Date.parse(iso) / 86_400_000;

  it("marks the first of each month inside the range", () => {
    expect(monthTicks(day("2026-12-16"), day("2027-03-19"), 6)).toEqual([
      { day: day("2027-01-01"), label: "Jan" },
      { day: day("2027-02-01"), label: "Feb" },
      { day: day("2027-03-01"), label: "Mar" },
    ]);
  });

  it("skips months when there is no room for each", () => {
    const ticks = monthTicks(day("2026-12-16"), day("2027-12-31"), 4);
    expect(ticks.map((t) => t.label)).toEqual(["Jan", "Apr", "Jul", "Oct"]);
  });
});
