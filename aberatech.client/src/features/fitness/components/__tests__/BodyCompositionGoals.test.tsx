import { describe, expect, it } from "vitest";
import type { BodyComposition } from "../../core/api";
import { monthYear, tiedSentence } from "../BodyCompositionGoals";

const neb: BodyComposition = {
  readingOn: "2026-12-16",
  readingPercent: 26.6,
  readingWeightLb: 173.4,
  leanLb: 127.3,
  targetPercent: 10,
  weightGoalLb: 165,
  neededLb: 134,
  neededLeanHeldLb: 141.4,
  leanForGoalAtWeightGoalLb: 148.5,
  rateLbPerWeek: 0.15,
  planRateLbPerWeek: 1.09,
  planLbPerWeek: 1.5,
  rows: [],
};

describe("BodyCompositionGoals", () => {
  it("says how the weight and body fat goals are tied", () => {
    expect(tiedSentence(neb)).toBe(
      "From 26.6% at 78.7 kg, you carry 57.7 kg of lean mass. 10% body fat needs about 60.8 kg as most lifters cut, or 64.1 kg if you keep all your lean mass. 10% at your 74.8 kg goal needs 67.4 kg of lean mass, 9.6 kg more than today.",
    );
  });

  it("leaves out the lean mass line when the weight goal already allows the body fat goal", () => {
    expect(
      tiedSentence({
        ...neb,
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
