import { describe, expect, it } from "vitest";
import type { BodyComposition } from "../../core/api";
import { monthYear, tiedSentence } from "../BodyCompositionGoals";

const reading: BodyComposition = {
  readingOn: "2026-12-12",
  readingPercent: 24,
  readingWeightLb: 176.4,
  leanLb: 134.1,
  targetPercent: 10,
  weightGoalLb: 156,
  neededLb: 142.6,
  neededLeanHeldLb: 149,
  leanForGoalAtWeightGoalLb: 140.4,
  rateLbPerWeek: 0.15,
  planRateLbPerWeek: 1.09,
  planLbPerWeek: 1.5,
  rows: [],
};

describe("BodyCompositionGoals", () => {
  it("says how the weight and body fat goals are tied", () => {
    expect(tiedSentence(reading)).toBe(
      "From 24% at 80 kg, you carry 60.8 kg of lean mass. 10% body fat needs about 64.7 kg as most lifters cut, or 67.6 kg if you keep all your lean mass. 10% at your 70.8 kg goal needs 63.7 kg of lean mass, 2.9 kg more than today.",
    );
  });

  it("leaves out the lean mass line when the weight goal already allows the body fat goal", () => {
    expect(
      tiedSentence({
        ...reading,
        weightGoalLb: 140,
        leanForGoalAtWeightGoalLb: 126,
      }),
    ).not.toContain("more than today");
  });

  it("gives a month and year, or says it is over ten years away", () => {
    expect(monthYear("2027-08-13")).toBe("Aug 2027");
    expect(monthYear(null)).toBe("over 10 years");
  });
});
