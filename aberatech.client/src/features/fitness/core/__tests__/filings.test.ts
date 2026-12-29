import { describe, expect, it } from "vitest";
import type {
  FiledPredictionDocument,
  FiledRow,
  Filing,
  GoalForecast,
  Summary,
} from "../api";
import { MILE_METERS, nextMonday } from "../buildWeek";
import {
  assumptionsText,
  filedRowFor,
  filingPlan,
  moved,
  movedCount,
  tierCounts,
} from "../filings";

// Easy at 10:00 to 11:00 a mile, the band the Training tab reads.
const easyBand = {
  zone: "E",
  fastSecPerKm: (600 * 1000) / MILE_METERS,
  slowSecPerKm: (660 * 1000) / MILE_METERS,
};

function summary(hours: number, paces = [easyBand]): Summary {
  return {
    trainingPaces: paces,
    measuredDose: { runningHours: hours },
  } as unknown as Summary;
}

function filed(partial: Partial<FiledRow>): FiledRow {
  return {
    key: "run-3200m",
    tier: "primary",
    row: 20,
    label: "3200 m run",
    metric: "run-3200m",
    unit: "s",
    lowerIsBetter: true,
    goal: 570,
    dueOn: "2031-12-22",
    predicted: 612,
    low: 588,
    high: 640,
    probability: 0.02,
    reachOn: null,
    method: "trajectory",
    evidence: "",
    model: null,
    dataThrough: "2026-12-21",
    hoursToReach: 11.9,
    ...partial,
  };
}

describe("filingPlan", () => {
  it("builds from the logged week to 72 km, then 24 weeks of the plan", () => {
    const today = new Date(Date.UTC(2026, 11, 22));
    const plan = filingPlan(summary(3.4), today);
    // 3.4 h at 6:31 a km is 31 km (19 miles). Five runs a week steps 8 km every
    // 4 weeks: 31, 39, 47, 55, 63, 71, 79. 79 opens the 72 km plan
    // in week 25.
    const opens = nextMonday(today);
    opens.setUTCDate(opens.getUTCDate() + 24 * 7);
    const ends = new Date(opens);
    ends.setUTCDate(ends.getUTCDate() + 24 * 7 - 1);

    expect(plan).toEqual({
      name: "Daniels' 72 km (45-mile) 1,500 m to 2-mile plan",
      startHours: 3.4,
      targetHours: 7.9,
      startMiles: 19,
      targetMiles: 45,
      buildEndsOn: opens.toISOString().slice(0, 10),
      planEndsOn: ends.toISOString().slice(0, 10),
    });
  });

  it("files no plan without an Easy pace or a logged week", () => {
    expect(filingPlan(summary(0))).toBeNull();
    expect(filingPlan(summary(3.4, []))).toBeNull();
  });
});

describe("moved", () => {
  const live = (projected: number | null) =>
    ({ projected }) as unknown as GoalForecast;

  it("reports a move of 1% or more of the filed value, in the row's unit", () => {
    expect(moved(filed({}), live(605))).toBe(-7);
    expect(moved(filed({}), live(618.2))).toBeCloseTo(6.2, 6);
  });

  it("ignores a move under 1% and a forecast with no projection", () => {
    expect(moved(filed({}), live(608))).toBeNull();
    expect(moved(filed({}), live(null))).toBeNull();
    expect(moved(filed({ predicted: null }), live(600))).toBeNull();
  });

  it("counts the moved goals for the summary line", () => {
    const filing = {
      filing: {
        rows: [
          filed({}),
          filed({
            key: "b",
            metric: "b",
            tier: "tertiary",
            predicted: 300,
            unit: "lb",
            lowerIsBetter: false,
          }),
        ],
      },
    } as unknown as Filing;
    const map = new Map([
      ["run-3200m", live(600)],
      ["b", live(301)],
    ]);
    expect(movedCount(filing, map)).toBe(1);
    expect(tierCounts(filing)).toEqual({ running: 1, tertiary: 1 });
    expect(filedRowFor(filing, "b")?.predicted).toBe(300);
    expect(filedRowFor(filing, null)).toBeNull();
    expect(filedRowFor(null, "b")).toBeNull();
  });
});

describe("assumptionsText", () => {
  it("names the running week, what rode beside it, and every factor", () => {
    const document = {
      week: {
        runningHours: 8.1,
        basis: "the week of Daniels' plan, 45 miles at Easy pace",
        loggedRunningHours: 3.09,
        liftingHours: 2.29,
        cardio: [
          { sport: "cycle", label: "bike", hours: 0.26, runningHours: 0.13 },
        ],
      },
      factors: [
        { id: "race-weight", name: "Race weight", on: true },
        { id: "cross-training", name: "Cross-training", on: true },
        { id: "ageing", name: "Ageing", on: false },
      ],
    } as unknown as FiledPredictionDocument;
    expect(assumptionsText(document)).toBe(
      "At 8.1 h/week of running, 2.3 h of lifting, and 0.3 h of other cardio (0.3 h bike, counted as 0.1 h of running), from the week of Daniels' plan, 45 miles at Easy pace. Your log's last 8 weeks show 3.1 h of running. Factors on: race weight, cross-training. Off: ageing.",
    );
  });

  it("says nothing for a filing made before it recorded them", () => {
    expect(
      assumptionsText({
        week: null,
        factors: null,
      } as unknown as FiledPredictionDocument),
    ).toBeNull();
  });
});
