// @vitest-environment jsdom
import { readFileSync } from "node:fs";
import {
  cleanup,
  fireEvent,
  render,
  screen,
  within,
} from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import type { BodyReport } from "../../core/api";
import BodyCompositionResearchCard, {
  ATHLETES,
  leanMassPoints,
  massLine,
  NOTION_PAGE,
  rateLine,
  runnersLine,
  topicsFor,
  youRows,
} from "../BodyCompositionResearchCard";

afterEach(cleanup);

// An invented athlete: 181.5 cm, a goal weight of 71.7 kg, and a Lose It
// budget of 1,350 kcal read for 14 December 2026.
const HEIGHT_CM = 181.5;
const GOAL_KG = 71.7;
const BUDGET = { kcal: 1350, on: "2026-12-14" };
const profile = { heightCm: HEIGHT_CM, goalWeightKg: GOAL_KG };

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

describe("youRows", () => {
  it("works lean mass, FFMI, and the goal row from the profile", () => {
    const [now, goal] = youRows(body(24), profile);
    const leanKg = 80 * (1 - 24 / 100);
    expect(now.label).toBe("You now, Dec 14, 2026");
    expect(now.bodyFat).toBe(24);
    expect(now.leanKg).toBeCloseTo(leanKg, 6);
    expect(now.ffmi).toBeCloseTo(leanKg / (HEIGHT_CM / 100) ** 2, 6);
    expect(goal.label).toBe("You at 71.7 kg, lean mass held");
    expect(goal.weightKg).toBe(GOAL_KG);
    expect(goal.leanKg).toBeCloseTo(leanKg, 6);
    expect(goal.bodyFat).toBeCloseTo((1 - leanKg / GOAL_KG) * 100, 6);
  });

  it("has no row without a body fat reading: nothing stands in for one", () => {
    expect(youRows(undefined, profile)).toEqual([]);
    expect(youRows(body(null), profile)).toEqual([]);
  });

  it("leaves FFMI blank until a height is on the profile", () => {
    const rows = youRows(body(24), { goalWeightKg: GOAL_KG });
    expect(rows.map((r) => r.ffmi)).toEqual([null, null]);
  });

  it("has no goal row without a goal weight, or at one under the lean mass", () => {
    expect(youRows(body(24), { heightCm: HEIGHT_CM })).toHaveLength(1);
    expect(
      youRows(body(24), { heightCm: HEIGHT_CM, goalWeightKg: 60 }),
    ).toHaveLength(1);
  });
});

describe("youRows with a DXA scan", () => {
  it("puts the DXA scan first, as the source of truth", () => {
    const [dxa, now, goal] = youRows(withDxa, profile);
    expect(dxa.label).toBe("You, DXA Dec 12, 2026");
    expect(dxa.method).toBe("DXA");
    expect(dxa.bodyFat).toBe(24);
    expect(now.bodyFat).toBe(23.6);
    expect(goal.label).toBe("You at 71.7 kg, DXA lean mass held");
    expect(goal.leanKg).toBeCloseTo(dxa.leanKg, 6);
  });

  it("tags the daily scale reading with its raw value and the correction", () => {
    const [, now] = youRows(withDxa, profile);
    expect(now.method).toBe("scale 19.1%, +4.50 to DXA");
  });

  it("says when a scale reading has no DXA to correct it", () => {
    const [now] = youRows(
      {
        ...body(19.1),
        latestBodyFatTag: {
          kind: "scale",
          label: "Withings scale, not corrected: no DXA scan is logged",
          scaleSource: "withings",
          rawPercent: 19.1,
          offsetPoints: null,
          dxaDate: null,
        },
      },
      profile,
    );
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

  it("draws the athlete's rows at the profile's height and goal weight", () => {
    render(
      <BodyCompositionResearchCard
        body={withDxa}
        kgPerWeek={0.5}
        heightCm={HEIGHT_CM}
        goalWeightKg={GOAL_KG}
        budget={BUDGET}
      />,
    );
    expect(screen.getByText(/Height is 181\.5 cm\./)).toBeTruthy();
    const scan = screen.getByText("You, DXA Dec 12, 2026").closest("tr");
    const cells = within(scan as HTMLElement)
      .getAllByRole("cell")
      .map((c) => c.textContent);
    // 80.01 kg at 24% is 60.8 kg of lean mass: 60.8 ÷ 1.815² = 18.5.
    expect(cells).toEqual([
      "You, DXA Dec 12, 2026",
      "1",
      "DXA",
      "181.5",
      "80.0",
      "24.0%",
      "19.2",
      "60.8",
      "18.5",
      "your scan",
    ]);
    expect(screen.getByText("You at 71.7 kg, DXA lean mass held")).toBeTruthy();
  });

  it("holds the athletes alone for a profile with no reading", () => {
    render(<BodyCompositionResearchCard />);
    const table = screen.getByRole("table", {
      name: "You against male athletes",
    });
    // The header row and one row an athlete group.
    expect(within(table).getAllByRole("row")).toHaveLength(ATHLETES.length + 1);
    expect(
      screen.getByText(/No body fat reading is logged, so the table holds/),
    ).toBeTruthy();
    expect(screen.getByText(/Your height is not set\./)).toBeTruthy();
  });

  it("says where to set a height that is missing, and leaves FFMI blank", () => {
    render(<BodyCompositionResearchCard body={body(24)} />);
    const now = screen.getByText("You now, Dec 14, 2026").closest("tr");
    const cells = within(now as HTMLElement)
      .getAllByRole("cell")
      .map((c) => c.textContent);
    expect(cells[3]).toBe("not set");
    expect(cells[8]).toBe("");
    expect(
      screen.getByText(/Set it on the Data tab, under Athlete profile/),
    ).toBeTruthy();
  });

  it("carries no number of one athlete in its source", () => {
    // Until 2026-12-31 the card held its owner's height, goal weight, and
    // calorie budget as constants, so the public bundle served them. They
    // are read from the signed-in profile now.
    const source = readFileSync(
      `${process.cwd()}/src/features/fitness/components/BodyCompositionResearchCard.tsx`,
      "utf8",
    );
    for (const name of [
      "HEIGHT_CM",
      "TARGET_KG",
      "BUDGET_KCAL",
      "ESTIMATED_BODY_FAT",
      "FALLBACK_WEIGHT_KG",
    ]) {
      expect(source).not.toContain(name);
    }
    expect(source).not.toMatch(/Height is \d/);
    expect(source).not.toMatch(/Lose It budget of \d/);
    expect(source).not.toMatch(/\d to [\d.]+ kg, all fat/);
  });
});

describe("leanMassPoints", () => {
  it("works protein and energy availability from the lean mass and the budget", () => {
    // A scan of 80 kg at 24% body fat is 60.8 kg of lean mass.
    const lines = leanMassPoints(60.8, BUDGET);
    expect(lines.protein).toContain("140 to 188 g a day");
    expect(lines.protein).toContain("60.8 kg");
    // (1,350 − 500) ÷ 60.8 = 14.0.
    expect(lines.energyAvailability).toContain(
      "(1,350 kcal, the Lose It budget for Dec 14, 2026, minus an assumed 500 kcal of exercise) ÷ 60.8 kg = 14.0 kcal/kg a day",
    );
    expect(lines.energyAvailability).toContain("inside the 9 to 25 band");
  });

  it("names the band a budget falls under", () => {
    const lines = leanMassPoints(60.8, { kcal: 900, on: "2026-12-14" });
    expect(lines.energyAvailability).toContain("= 6.6 kcal/kg a day");
    expect(lines.energyAvailability).toContain("below the 9 to 25 band");
  });

  it("works no energy availability without a budget", () => {
    const lines = leanMassPoints(60.8, null);
    expect(lines.protein).toContain("140 to 188 g a day");
    expect(lines.energyAvailability).toBe(
      "Energy availability is not worked: no calorie budget has been read from Lose It.",
    );
  });

  it("works neither line without a lean mass", () => {
    const lines = leanMassPoints(null, BUDGET);
    expect(lines.protein).toBe(
      "Your protein range is not worked: no body fat reading is logged.",
    );
    expect(lines.energyAvailability).toBe(
      "Energy availability is not worked: no body fat reading is logged.",
    );
  });

  it("puts both lines in the cut topic and leaves no stand-in", () => {
    const topics = topicsFor({
      leanKg: 60.8,
      weightKg: 80,
      kgPerWeek: 0.5,
      goalWeightKg: GOAL_KG,
      budget: BUDGET,
    });
    const cut = topics.find((t) => t.title === "How fast to lose, and protein");
    expect(cut?.points.some((p) => p.includes("140 to 188 g"))).toBe(true);
    for (const topic of [...topics, ...topicsFor({})]) {
      for (const point of topic.points) expect(point).not.toMatch(/^\{/);
    }
  });
});

describe("massLine", () => {
  it("works the loss to the goal weight at Hoogkamer's ratio", () => {
    // 80 to 71.7 kg is 8.3 ÷ 80 = 10.4% less mass, and 10.375 × 0.7 = 7.3.
    expect(massLine(80, GOAL_KG)).toBe(
      "80 to 71.7 kg, all fat, is 10.4% less mass. At Hoogkamer's 0.7 ratio that is worth about 7.3% of race time at the same fitness. This is arithmetic, not a measured result.",
    );
  });

  it("gives the ratio alone without a weight, a goal, or a loss", () => {
    const ratio =
      "Each 1% of mass lost as fat is worth about 0.7% of race time at the same fitness, at Hoogkamer's 0.7 ratio. This is arithmetic, not a measured result.";
    expect(massLine(null, GOAL_KG)).toBe(ratio);
    expect(massLine(80, null)).toBe(ratio);
    expect(massLine(70, GOAL_KG)).toBe(ratio);
  });

  it("is the last point of the running topic", () => {
    const [running] = topicsFor({ weightKg: 80, goalWeightKg: GOAL_KG });
    expect(running.title).toBe("Why weight and fat matter for running");
    expect(running.points[running.points.length - 1]).toBe(
      massLine(80, GOAL_KG),
    );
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

  it("says so when no weigh-in is logged", () => {
    expect(rateLine(null, 1)).toBe(
      "No weigh-in is logged, so the rate is not checked.",
    );
  });
});

describe("runnersLine", () => {
  it("is the runner rows' FFMI range at the athlete's height", () => {
    const ffmi = ATHLETES.filter(
      (r) => /runner|cross-country|Kenyan/.test(r.group) && r.ffmi !== null,
    ).map((r) => r.ffmi as number);
    expect([Math.min(...ffmi), Math.max(...ffmi)]).toEqual([17.2, 19.1]);
    // 1.815² is 3.294: 17.2 × 3.294 = 56.7 and 19.1 × 3.294 = 62.9.
    const line =
      "Runners are light because they carry little lean mass, not only little fat. At your height their FFMI of 17.2 to 19.1 is 56.7 to 62.9 kg of lean mass, and you carry 60.8 kg. Matching their body fat takes no lean mass off.";
    expect(runnersLine(60.8, HEIGHT_CM)).toBe(line);
    render(<BodyCompositionResearchCard body={withDxa} {...profile} />);
    expect(screen.getByText(line)).toBeTruthy();
  });

  it("gives no lean mass without a reading or a height", () => {
    const line =
      "Runners are light because they carry little lean mass, not only little fat. Matching their body fat takes no lean mass off.";
    expect(runnersLine(null, HEIGHT_CM)).toBe(line);
    expect(runnersLine(60.8, null)).toBe(line);
  });
});
