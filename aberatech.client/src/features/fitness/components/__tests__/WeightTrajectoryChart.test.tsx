// @vitest-environment jsdom
import { act, cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { WeightPath, WeightTrajectory } from "../../core/api";
import WeightTrajectoryChart, {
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
    expect(weightTicks(60, 210)).toEqual([100, 150, 200]);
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

describe("the chart", () => {
  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
  });

  const path = (name: string, on: string, latest?: string): WeightPath => ({
    name,
    kgPerWeek: 1,
    on,
    earliest: latest ? on : null,
    latest: latest ?? null,
  });

  /** Invented: 80 kg on 1 November, with 70 kg as the goal. */
  const weight = (...paths: WeightPath[]): WeightTrajectory => ({
    reading: "",
    notes: [],
    goalKg: 70,
    levelOn: "2026-11-01",
    levelKg: 80,
    weighIns: [{ date: "2026-11-01", kg: 80 }],
    paths,
    steps: [],
  });

  // At 640 wide the plot ends at 626, the goal sits at 218, and 80 kg at 26.
  const EDGE = 626;
  const GOAL = 218;
  const chart = () => screen.getByRole("img");
  const lineIn = (color: string) => {
    const line = chart().querySelector(`line[stroke="var(--weight-${color})"]`);
    return ["x1", "y1", "x2", "y2"].map((k) => Number(line?.getAttribute(k)));
  };

  it("cuts a slow scale path at the edge, on its own slope", () => {
    // The expected path takes 100 days and the scale's takes 400.
    render(
      <WeightTrajectoryChart
        weight={weight(
          path("Expected", "2027-02-09"),
          path("Scale so far", "2027-12-06"),
        )}
      />,
    );

    expect(lineIn("expected")).toEqual([34, 26, EDGE, GOAL]);
    expect(lineIn("scale")).toEqual([34, 26, EDGE, 26 + (GOAL - 26) / 4]);
    expect(chart().textContent).toContain("Expected 9 Feb");
    expect(chart().textContent).not.toContain("Scale 6 Dec");
  });

  it("cuts a long range at the edge, above the goal", () => {
    // The range runs 500 days. The chart shows 250 of them.
    render(
      <WeightTrajectoryChart
        weight={weight(path("Expected", "2027-02-09", "2028-03-15"))}
      />,
    );

    const band = chart().querySelector("path")?.getAttribute("d");
    expect(band).toMatch(
      new RegExp(`L${EDGE},${GOAL}L${EDGE},${26 + (GOAL - 26) / 2}Z$`),
    );
  });

  it("draws a path it has no style for", () => {
    render(
      <WeightTrajectoryChart weight={weight(path("New", "2027-02-09"))} />,
    );

    expect(lineIn("expected")).toEqual([34, 26, EDGE, GOAL]);
    screen.getByRole("cell", { name: "New" });
  });

  it("takes the width of its box, and keeps it when the box is hidden", () => {
    let resize = (_: number) => {};
    const disconnect = vi.fn();
    vi.stubGlobal(
      "ResizeObserver",
      class {
        constructor(told: (entries: { contentRect: object }[]) => void) {
          resize = (width) => told([{ contentRect: { width } }]);
        }
        observe() {}
        disconnect = disconnect;
      },
    );
    const { unmount } = render(
      <WeightTrajectoryChart weight={weight(path("Expected", "2027-02-09"))} />,
    );
    expect(chart().getAttribute("viewBox")).toBe("0 0 640 300");

    act(() => resize(340));
    expect(chart().getAttribute("viewBox")).toBe("0 0 340 300");
    expect(lineIn("expected")).toEqual([34, 26, 326, GOAL]);

    act(() => resize(0));
    expect(chart().getAttribute("viewBox")).toBe("0 0 340 300");

    unmount();
    expect(disconnect).toHaveBeenCalledOnce();
  });
});
