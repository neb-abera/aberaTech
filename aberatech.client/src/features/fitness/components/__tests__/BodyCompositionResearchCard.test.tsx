// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import type { BodyReport } from "../../core/api";
import BodyCompositionResearchCard, {
  ATHLETES,
  leanMassPoints,
  NOTION_PAGE,
  rateLine,
  topicsFor,
  youRows,
} from "../BodyCompositionResearchCard";

afterEach(cleanup);

const body = (bodyFatPercent: number | null, weightKg = 77.1): BodyReport => ({
  points: [
    {
      date: "2026-12-14",
      weightKg,
      bodyFatPercent,
      leanMassKg: null,
    },
  ],
  latestBodyFatPercent: bodyFatPercent,
  latestLeanMassKg: null,
  cohortRateByBodyFat: null,
  cohortRateByLeanMass: null,
});

describe("youRows", () => {
  it("matches the Notion page at 77.1 kg and 18% estimated", () => {
    const [now, target] = youRows(body(null));
    expect(now.label).toMatch(/estimated/);
    expect(Math.round(now.leanKg * 2.20462)).toBe(139);
    expect(now.ffmi.toFixed(1)).toBe("20.8");
    expect(target.bodyFat.toFixed(1)).toBe("12.9");
  });

  it("uses a logged reading over the estimate", () => {
    const [now] = youRows(body(14));
    expect(now.label).toBe("You now, Dec 14, 2026");
    expect(now.bodyFat).toBe(14);
  });
});

describe("youRows with a DXA scan", () => {
  // 16 Dec 2026: DXA 26.6% at 174.0 lb. The scale read 21.72% that morning,
  // so +4.88 points. 18 Dec: the scale read 20.46%, corrected to 25.34%.
  const withDxa: BodyReport = {
    ...body(25.34, 78.267),
    latestBodyFatTag: {
      kind: "scale-corrected",
      label:
        "Withings scale, corrected +4.88 points to the DXA scan of 2026-12-16",
      scaleSource: "withings",
      rawPercent: 20.46,
      offsetPoints: 4.88,
      dxaDate: "2026-12-16",
    },
    latestDxa: { date: "2026-12-16", bodyFatPercent: 26.6, weightKg: 78.93 },
  };

  it("puts the DXA scan first, as the source of truth", () => {
    const [dxa, now, target] = youRows(withDxa);
    expect(dxa.label).toBe("You, DXA Dec 16, 2026");
    expect(dxa.method).toBe("DXA");
    expect(dxa.bodyFat).toBe(26.6);
    expect(now.bodyFat).toBe(25.34);
    expect(target.label).toBe("You at 72.6 kg, DXA lean mass held");
    expect(target.leanKg).toBeCloseTo(dxa.leanKg, 6);
  });

  it("tags the daily scale reading with its raw value and the correction", () => {
    const [, now] = youRows(withDxa);
    expect(now.method).toBe("scale 20.5%, +4.88 to DXA");
  });

  it("says when a scale reading has no DXA to correct it", () => {
    const [now] = youRows({
      ...body(20.46),
      latestBodyFatTag: {
        kind: "scale",
        label: "Withings scale, not corrected: no DXA scan is logged",
        scaleSource: "withings",
        rawPercent: 20.46,
        offsetPoints: null,
        dxaDate: null,
      },
    });
    expect(now.method).toBe("scale, not corrected");
  });
});

describe("BodyCompositionResearchCard", () => {
  it("shows every athlete row with its source link", () => {
    render(<BodyCompositionResearchCard body={body(null)} />);
    for (const row of ATHLETES) {
      expect(screen.getByText(row.group)).toBeTruthy();
      expect(
        screen
          .getByRole("link", { name: row.source.label })
          .getAttribute("href"),
      ).toBe(row.source.url);
    }
  });

  it("links the Notion page", () => {
    render(<BodyCompositionResearchCard />);
    expect(
      screen
        .getByRole("link", { name: "Open the full research in Notion" })
        .getAttribute("href"),
    ).toBe(NOTION_PAGE);
  });

  it("opens a topic to its notes", () => {
    render(<BodyCompositionResearchCard />);
    fireEvent.click(screen.getByRole("button", { name: /How low is too low/ }));
    expect(screen.getByText(/sets no body fat cutoff/)).toBeTruthy();
  });
});

describe("leanMassPoints", () => {
  it("works protein and energy availability from the DXA lean mass", () => {
    // 16 Dec 2026 DXA: 173.4 lb at 26.6% body fat is 57.7 kg of lean mass.
    const lines = leanMassPoints(57.73);
    expect(lines.protein).toContain("133 to 179 g a day");
    expect(lines.protein).toContain("57.7 kg");
    expect(lines.energyAvailability).toContain("939 kcal");
    expect(lines.energyAvailability).toContain("÷ 57.7 kg = 7.6 kcal/kg");
    expect(lines.energyAvailability).toContain("below the 9 to 25 band");
  });

  it("puts both lines in the cut topic and leaves no stand-in", () => {
    const topics = topicsFor(57.73);
    const cut = topics.find((t) => t.title === "How fast to lose, and protein");
    expect(cut?.points.some((p) => p.includes("133 to 179 g"))).toBe(true);
    for (const topic of topics) {
      for (const point of topic.points) expect(point).not.toMatch(/^\{/);
    }
  });
});

describe("rateLine", () => {
  it("checks the 17 Dec plan of 1 kg a week at 78.9 kg against Helms", () => {
    const line = rateLine(174 / 2.20462, 1);
    expect(line).toContain("1.00 kg a week");
    expect(line).not.toContain("lb");
    expect(line).toContain("1.27%");
    expect(line).toContain("above Helms' 0.5 to 1%");
  });

  it("says so when no plan is set", () => {
    expect(rateLine(78, null)).toMatch(/No weight plan is set/);
  });
});
