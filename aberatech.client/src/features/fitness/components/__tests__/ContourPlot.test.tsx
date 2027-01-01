// @vitest-environment jsdom
import { cleanup, render } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import type { SurfaceResult } from "../../core/api";
import ContourPlot, { fieldNote, targetOnField } from "../ContourPlot";

afterEach(cleanup);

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

const draw = (targetSeconds: number | null) => {
  const view = render(
    <ContourPlot
      surface={field(targetSeconds)}
      currentAcross={6}
      currentDown={6}
    />,
  );
  const svg = view.container.querySelector("svg");
  if (!svg) throw new Error("no chart");
  return {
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
    expect(targetOnField(field(700)).target).toBe("none");
    expect(targetOnField(field(860)).target).toBe("none");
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
        "Predicted race time over WeeklyHours and Months",
      );
      cleanup();
    }
  });
});
