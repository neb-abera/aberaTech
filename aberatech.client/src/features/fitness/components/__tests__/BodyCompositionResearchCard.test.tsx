// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import type { BodyReport } from "../../core/api";
import BodyCompositionResearchCard, {
  ATHLETES,
  BUDGET_KCAL,
  ESTIMATED_BODY_FAT,
  HEIGHT_CM,
  leanMassPoints,
  NOTION_PAGE,
  rateLine,
  topicsFor,
  youRows,
} from "../BodyCompositionResearchCard";

afterEach(cleanup);

const body = (bodyFatPercent: number | null, weightKg = 80): BodyReport => ({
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
  it("works lean mass, FFMI, and the target row from 80 kg and the estimate", () => {
    const [now, target] = youRows(body(null));
    const leanKg = 80 * (1 - ESTIMATED_BODY_FAT / 100);
    expect(now.label).toMatch(/estimated/);
    expect(now.leanKg).toBeCloseTo(leanKg, 6);
    expect(now.ffmi).toBeCloseTo(leanKg / (HEIGHT_CM / 100) ** 2, 6);
    expect(target.leanKg).toBeCloseTo(leanKg, 6);
    expect(target.bodyFat).toBeCloseTo((1 - leanKg / target.weightKg) * 100, 6);
  });

  it("uses a logged reading over the estimate", () => {
    const [now] = youRows(body(14));
    expect(now.label).toBe("You now, Dec 14, 2026");
    expect(now.bodyFat).toBe(14);
  });
});

describe("youRows with a DXA scan", () => {
  // The scan read 24% at 80 kg. The scale read 19.5% that morning, so +4.5
  // points. Two days later the scale read 19.1%, corrected to 23.6%.
  const withDxa: BodyReport = {
    ...body(23.6, 79.6),
    latestBodyFatTag: {
      kind: "scale-corrected",
      label:
        "Withings scale, corrected +4.5 points to the DXA scan of 2026-12-12",
      scaleSource: "withings",
      rawPercent: 19.1,
      offsetPoints: 4.5,
      dxaDate: "2026-12-12",
    },
    latestDxa: { date: "2026-12-12", bodyFatPercent: 24, weightKg: 80.01 },
  };

  it("puts the DXA scan first, as the source of truth", () => {
    const [dxa, now, target] = youRows(withDxa);
    expect(dxa.label).toBe("You, DXA Dec 12, 2026");
    expect(dxa.method).toBe("DXA");
    expect(dxa.bodyFat).toBe(24);
    expect(now.bodyFat).toBe(23.6);
    expect(target.label).toMatch(/^You at [\d.]+ kg, DXA lean mass held$/);
    expect(target.leanKg).toBeCloseTo(dxa.leanKg, 6);
  });

  it("tags the daily scale reading with its raw value and the correction", () => {
    const [, now] = youRows(withDxa);
    expect(now.method).toBe("scale 19.1%, +4.50 to DXA");
  });

  it("says when a scale reading has no DXA to correct it", () => {
    const [now] = youRows({
      ...body(19.1),
      latestBodyFatTag: {
        kind: "scale",
        label: "Withings scale, not corrected: no DXA scan is logged",
        scaleSource: "withings",
        rawPercent: 19.1,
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
    // A scan of 80 kg at 24% body fat is 60.8 kg of lean mass.
    const lines = leanMassPoints(60.8);
    const available = ((BUDGET_KCAL - 500) / 60.8).toFixed(1);
    expect(lines.protein).toContain("140 to 188 g a day");
    expect(lines.protein).toContain("60.8 kg");
    expect(lines.energyAvailability).toContain(
      `${BUDGET_KCAL.toLocaleString("en-US")} kcal`,
    );
    expect(lines.energyAvailability).toContain(
      `÷ 60.8 kg = ${available} kcal/kg`,
    );
    expect(lines.energyAvailability).toContain("below the 9 to 25 band");
  });

  it("puts both lines in the cut topic and leaves no stand-in", () => {
    const topics = topicsFor(60.8);
    const cut = topics.find((t) => t.title === "How fast to lose, and protein");
    expect(cut?.points.some((p) => p.includes("140 to 188 g"))).toBe(true);
    for (const topic of topics) {
      for (const point of topic.points) expect(point).not.toMatch(/^\{/);
    }
  });
});

describe("rateLine", () => {
  it("checks a plan of 1 kg a week at 80 kg against Helms", () => {
    const line = rateLine(80, 1);
    expect(line).toContain("1.00 kg a week");
    expect(line).not.toContain("lb");
    expect(line).toContain("1.25%");
    expect(line).toContain("above Helms' 0.5 to 1%");
  });

  it("says so when no plan is set", () => {
    expect(rateLine(78, null)).toMatch(/No weight plan is set/);
  });
});
