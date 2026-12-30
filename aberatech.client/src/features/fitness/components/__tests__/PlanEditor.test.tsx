import { describe, expect, it } from "vitest";
import { twoWeeks } from "../../core/__tests__/plan.fixture";
import { ATHLETIC, danielsWeek } from "../doses";
import { planFromPreset } from "../PlanEditor";

const daniels = danielsWeek(twoWeeks, 1.2);
if (!daniels) throw new Error("the fixture holds a week");

describe("planFromPreset", () => {
  it("opens on 8 h of running and 3 h of strength, split near 80% easy", () => {
    const plan = planFromPreset(ATHLETIC);
    expect(plan.totalHours).toBe(8);
    expect(plan.strengthHours).toBe(3);
    expect(plan.easyHours + plan.thresholdHours + plan.intervalHours).toBe(8);
    expect(plan.easyHours / plan.totalHours).toBeGreaterThanOrEqual(0.8);
  });

  it("gives the Daniels plan's average week, its repetitions as intervals", () => {
    const plan = planFromPreset(daniels, "zones");
    expect(plan.totalHours).toBe(2.88);
    expect(plan.intervalHours).toBe(0.1);
    expect(plan.thresholdHours).toBe(0);
    expect(plan.easyHours).toBeCloseTo(2.78, 6);
    expect(plan.strengthHours).toBe(1.2);
  });

  it("offers no Daniels week without a plan", () => {
    expect(danielsWeek([], 1.2)).toBeNull();
  });
});

describe("written plans", () => {
  it("marks only the Daniels plan as written, so only it takes compliance", () => {
    expect(planFromPreset(daniels).written).toBe(true);
    expect(planFromPreset(ATHLETIC).written).toBe(false);
  });
});
