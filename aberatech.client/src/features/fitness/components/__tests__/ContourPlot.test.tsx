// @vitest-environment jsdom
import { cleanup, fireEvent, render } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import SiteTheme from "../../../../test/SiteTheme";
import type { SurfaceResult } from "../../core/api";
import { monthsWithDate } from "../../core/format";
import ContourPlot, { fieldNote, targetOnField } from "../ContourPlot";

afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

/** An invented day for the tests that read a date off the chart. */
const TODAY = new Date(2030, 0, 15);

/** An invented field: 11:40 at its fastest corner, 14:20 at its slowest. */
const field = (targetSeconds: number | null): SurfaceResult => ({
  across: "WeeklyHours",
  down: "Months",
  acrossValues: [4, 6, 8],
  downValues: [3, 6, 9],
  seconds: [
    [860, 815, 775],
    [815, 775, 735],
    [775, 735, 700],
  ],
  targetSeconds,
});

/** An invented field with one time everywhere. */
const level = (targetSeconds: number): SurfaceResult => ({
  ...field(targetSeconds),
  seconds: [
    [700, 700, 700],
    [700, 700, 700],
    [700, 700, 700],
  ],
});

/** An invented field whose fastest and slowest times each sit at two points. */
const twice = (targetSeconds: number): SurfaceResult => ({
  ...field(targetSeconds),
  seconds: [
    [700, 800, 700],
    [800, 830, 800],
    [860, 800, 860],
  ],
});

/** The invented field with every time moved by a part of a second. */
const shifted = (targetSeconds: number, by: number): SurfaceResult => ({
  ...field(targetSeconds),
  seconds: field(targetSeconds).seconds.map((row) => row.map((v) => v + by)),
});

const draw = (targetSeconds: number | null) => {
  const view = render(
    <ContourPlot
      surface={field(targetSeconds)}
      acrossLabel="Weekly hours"
      downLabel="Date"
      currentAcross={6}
      currentDown={6}
    />,
    { wrapper: SiteTheme },
  );
  const svg = view.container.querySelector("svg");
  if (!svg) throw new Error("no chart");
  return {
    svg,
    label: svg.getAttribute("aria-label") ?? "",
    // The target's line is the chart's only open path this wide.
    segments: svg.querySelectorAll('path[fill="none"][stroke-width="2.5"]')
      .length,
    words: [...svg.querySelectorAll("text")]
      .map((text) => text.textContent ?? "")
      .filter((said) => said.startsWith("target")),
  };
};

describe("targetOnField", () => {
  it("says where the target sits against the field's times", () => {
    expect(targetOnField(field(null)).target).toBe("none");
    expect(targetOnField(field(750))).toEqual({
      target: "line",
      fastest: 700,
      slowest: 860,
    });
    expect(targetOnField(field(600)).target).toBe("faster");
    expect(targetOnField(field(1200)).target).toBe("slower");
  });

  it("counts no line for a target that only touches a corner", () => {
    expect(targetOnField(field(700)).target).toBe("fastest");
    expect(targetOnField(field(860)).target).toBe("slowest");
  });

  it("knows a field where every time is the target", () => {
    expect(targetOnField(level(700)).target).toBe("every");
    expect(targetOnField(level(600)).target).toBe("faster");
  });
});

describe("fieldNote", () => {
  // The sentence names no color. The line takes the shade of the word
  // "target", and that shade differs between the light and dark schemes.
  it("names the target's line only when the field draws one", () => {
    expect(fieldNote(field(750))).toBe(
      "The line is every combination that hits your target exactly.",
    );
    expect(fieldNote(null)).toBe("");
    expect(fieldNote(field(null))).toBe("");
  });

  it("gives the field's range and the target when the target is outside it", () => {
    expect(fieldNote(field(600))).toBe(
      "No combination on this field reaches your target of 10:00. Its times run from 11:40 to 14:20.",
    );
    expect(fieldNote(field(1200))).toBe(
      "Every combination on this field beats your target of 20:00. Its times run from 11:40 to 14:20.",
    );
    expect(fieldNote(field(600))).not.toMatch(/hits your target exactly/);
  });

  // A target equal to the field's fastest or slowest time is reached at one
  // point. A point draws no line, and before this the sentence was empty.
  it("says a target at either end of the field's times is reached at one point", () => {
    expect(fieldNote(field(700))).toBe(
      "Your target of 11:40 is the fastest time on this field. One combination reaches it, and a single point draws no line.",
    );
    expect(fieldNote(field(860))).toBe(
      "Your target of 14:20 is the slowest time on this field. One combination gives it, and every other combination beats it.",
    );
  });

  it("counts the points when an end of the field's times sits at more than one", () => {
    expect(fieldNote(twice(700))).toBe(
      "Your target of 11:40 is the fastest time on this field. 2 separate combinations reach it, and a single point draws no line.",
    );
    expect(fieldNote(twice(860))).toBe(
      "Your target of 14:20 is the slowest time on this field. 2 separate combinations give it, and every other combination beats it.",
    );
  });

  it("gives the gap in place of a range that would repeat the target's time", () => {
    // The fastest time is 11:40.4 and reads 11:40, the same as the target.
    expect(fieldNote(shifted(700, 0.4))).toBe(
      "No combination on this field reaches your target of 11:40. Its fastest time is less than one second slower.",
    );
    // The slowest time is 14:19.6 and reads 14:20, the same as the target.
    expect(fieldNote(shifted(860, -0.4))).toBe(
      "Every combination on this field beats your target of 14:20. Its slowest time is less than one second faster.",
    );
  });

  it("says so when every combination gives the target", () => {
    expect(fieldNote(level(700))).toBe(
      "Every combination on this field gives your target of 11:40.",
    );
  });
});

describe("ContourPlot", () => {
  it("draws the line and the word that names it for a target on the field", () => {
    const chart = draw(750);
    expect(chart.segments).toBeGreaterThan(0);
    expect(chart.words).toEqual(["target 12:30"]);
    expect(chart.label).toMatch(/with the line that hits the target$/);
  });

  // On 2026-12-31 the chart drew the word "target" and its time beside no line.
  it("draws no word and names no line for a target outside the field", () => {
    for (const target of [600, 1200, null]) {
      const chart = draw(target);
      expect(chart.segments, `target ${target}`).toBe(0);
      expect(chart.words, `target ${target}`).toEqual([]);
      expect(chart.label, `target ${target}`).toBe(
        "Predicted race time over weekly hours and date",
      );
      cleanup();
    }
  });

  it("draws no line and no word for a target at either end of the field's times", () => {
    for (const target of [700, 860]) {
      const chart = draw(target);
      expect(chart.segments, `target ${target}`).toBe(0);
      expect(chart.words, `target ${target}`).toEqual([]);
      expect(chart.label, `target ${target}`).not.toMatch(/line/);
      cleanup();
    }
  });

  // A screen reader heard the code's names for the factors, such as
  // "RaceMassKg". Both labels now carry the names the page's menus show.
  it("names its factors as the page does, for a screen reader", () => {
    const view = render(
      <ContourPlot
        surface={{ ...field(null), across: "RaceMassKg", down: "Months" }}
        acrossLabel="Race weight"
        downLabel="Date"
        currentAcross={6}
        currentDown={6}
        onPick={() => {}}
      />,
      { wrapper: SiteTheme },
    );
    expect(view.getByRole("img").getAttribute("aria-label")).toBe(
      "Predicted race time over race weight and date",
    );
    expect(view.getByRole("button").getAttribute("aria-label")).toBe(
      "Pick a combination of race weight and date. Arrow keys move both.",
    );
    expect(view.container.innerHTML).not.toMatch(/RaceMassKg|Months/);
  });

  // The menu calls this factor "Date", and the axis and the box wrote a bare
  // count of months under it.
  describe("a date on the field", () => {
    const drawOn = () => {
      vi.useFakeTimers({ toFake: ["Date"] });
      vi.setSystemTime(TODAY);
      return draw(null);
    };

    it("marks the axis with months of a year", () => {
      const ticks = Array.from(drawOn().svg.querySelectorAll("text")).map(
        (text) => text.textContent,
      );
      expect(ticks).toContain("Apr 2030");
      expect(ticks).toContain("Oct 2030");
      expect(ticks.filter((tick) => /^\d+mo$/.test(tick ?? ""))).toEqual([]);
    });

    it("gives the date in the box as the answer writes it", () => {
      const { svg } = drawOn();
      // jsdom lays nothing out, so the chart is told its drawing fills the
      // screen one to one. The pointer then lands nearest the first point.
      Object.assign(svg, {
        getScreenCTM: () => ({
          inverse: () => ({ a: 1, b: 0, c: 0, d: 1, e: 0, f: 0 }),
        }),
      });
      const area = svg.querySelector('rect[fill="transparent"]');
      if (!area) throw new Error("no hover area");
      fireEvent.pointerMove(area, { clientX: 0, clientY: 0 });
      const lines = Array.from(
        svg.querySelectorAll('[data-testid="hover-readout"] text'),
      ).map((text) => text.textContent);
      expect(lines).toEqual([
        "race time 14:20",
        "Weekly hours: 4.0h",
        "Date: 3.0 months (Apr 2030)",
      ]);
      // The answer under the factors writes a date with this same function.
      expect(lines[2]).toBe(`Date: ${monthsWithDate(3, TODAY)}`);
    });
  });

  // On 2027-01-01 a tap set a plan, the field was drawn again around it, and
  // the box kept its old cell, which then stood for another combination.
  it("reads the plan a click set, after the field is drawn again", () => {
    const plot = (surface: SurfaceResult, across: number, down: number) => (
      <ContourPlot
        surface={surface}
        acrossLabel="Weekly hours"
        downLabel="Strength hours"
        currentAcross={across}
        currentDown={down}
        onPick={() => {}}
      />
    );
    const before: SurfaceResult = { ...field(null), down: "StrengthHours" };
    const view = render(plot(before, 6, 6), { wrapper: SiteTheme });
    const svg = view.getByRole("img");
    Object.assign(svg, {
      getScreenCTM: () => ({
        inverse: () => ({ a: 1, b: 0, c: 0, d: 1, e: 0, f: 0 }),
      }),
    });
    const area = svg.querySelector('rect[fill="transparent"]');
    if (!area) throw new Error("no hover area");
    fireEvent.pointerDown(area, { clientX: 0, clientY: 0 });
    fireEvent.click(area);
    view.rerender(plot({ ...before, acrossValues: [6, 8, 10] }, 7, 4.5));

    const box = view.getByTestId("hover-readout");
    expect(
      Array.from(box.querySelectorAll("text")).map((t) => t.textContent),
      // Halfway between the four points around it: 860, 815, 815, and 775 s.
    ).toEqual([
      "race time 13:36",
      "Weekly hours: 7.0h",
      "Strength hours: 4.5h",
    ]);
    // The chart's ring marks the plan. A dot of the box's own would hide it.
    expect(box.querySelector("circle")).toBeNull();
  });

  // On 2027-01-01 a finger on the iPhone showed a dot and another point's
  // values until it lifted, and the plan's values after.
  it("waits for the tap to land before it reads a touch", () => {
    const view = render(
      <ContourPlot
        surface={{ ...field(null), down: "StrengthHours" }}
        acrossLabel="Weekly hours"
        downLabel="Strength hours"
        currentAcross={6}
        currentDown={6}
        onPick={() => {}}
      />,
      { wrapper: SiteTheme },
    );
    const svg = view.getByRole("img");
    Object.assign(svg, {
      getScreenCTM: () => ({
        inverse: () => ({ a: 1, b: 0, c: 0, d: 1, e: 0, f: 0 }),
      }),
    });
    const area = svg.querySelector('rect[fill="transparent"]');
    if (!area) throw new Error("no hover area");
    const at = (x: number) => ({
      clientX: x,
      clientY: 90,
      pointerType: "touch",
    });
    fireEvent.pointerDown(area, at(100));
    fireEvent.pointerMove(area, at(103));
    expect(view.queryByTestId("hover-readout")).toBeNull();
    fireEvent.click(area, at(103));
    expect(view.getByTestId("hover-readout").textContent).toContain(
      "Weekly hours: 6.0h",
    );

    // A finger that slides along the field reads the values under it.
    fireEvent.pointerDown(area, at(100));
    fireEvent.pointerMove(area, at(160));
    expect(
      view.getByTestId("hover-readout").querySelector("circle"),
    ).not.toBeNull();
  });
});
