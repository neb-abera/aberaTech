import { describe, expect, it } from "vitest";
import { buildWeek, ladder, layout, nextMonday, planKm } from "../buildWeek";

const easy: [number, number] = [373, 410]; // 6:13 to 6:50 a km
const monday = new Date(Date.UTC(2026, 11, 14));

describe("buildWeek", () => {
  it("puts 30% of a 32 km week in the long run and splits the rest", () => {
    const plan = buildWeek({ km: 32, runs: 5, easy, start: monday });
    expect(plan.longKm).toBeCloseTo(9.6, 6);
    expect(plan.otherKm).toBeCloseTo(5.6, 6);
    expect(plan.otherMinutes).toBeCloseTo((5.6 * 391.5) / 60, 6);
    expect(plan.shortRuns).toBe(false);
    expect(plan.days.map((d) => d.kind)).toEqual([
      "L",
      "Q",
      "E",
      "Rest",
      "Q",
      "E",
      "Rest",
    ]);
    const total = plan.days.reduce((sum, d) => sum + d.km, 0);
    expect(total).toBeCloseTo(32, 6);
  });

  it("uses 25% above 64 km and stops the long run at 150 minutes", () => {
    const plan = buildWeek({ km: 160, runs: 7, easy, start: monday });
    expect(plan.longShare).toBe(0.25);
    expect(plan.longCapped).toBe(true);
    expect((plan.longKm * 391.5) / 60).toBeCloseTo(150, 6);
  });

  it("flags runs under 30 minutes", () => {
    const plan = buildWeek({ km: 16, runs: 7, easy, start: monday });
    expect(plan.shortRuns).toBe(true);
  });

  it("gives Mod as Easy less 12 to 19 seconds a km", () => {
    const plan = buildWeek({ km: 32, runs: 5, easy, start: monday });
    // Daniels' 20 to 30 seconds a mile, off the middle of the Easy band.
    expect(plan.modSecPerKm[0]).toBeCloseTo(391.5 - 18.64, 1);
    expect(plan.modSecPerKm[1]).toBeCloseTo(391.5 - 12.43, 1);
  });

  it("refuses a week out of range", () => {
    expect(() => buildWeek({ km: 4, runs: 5, easy, start: monday })).toThrow(
      "Distance a week: 5 to 240 km.",
    );
    expect(() => layout(2)).toThrow("Runs a week");
  });
});

describe("ladder", () => {
  it("adds 1.6 km per run every 4 weeks and marks both plans", () => {
    const steps = ladder(32, 5, monday);
    expect(steps.map((s) => s.km)).toEqual([
      32, 40, 48, 56, 64, 72, 80, 89, 97,
    ]);
    expect(steps.map((s) => s.week)).toEqual([1, 5, 9, 13, 17, 21, 25, 29, 33]);
    expect(steps[5]).toMatchObject({ starts: "2027-05-03", opens: 45 });
    expect(steps[8]).toMatchObject({ starts: "2027-07-26", opens: 60 });
    expect(steps.filter((s) => s.opens !== null)).toHaveLength(2);
  });

  it("steps at most 16 km and names the highest plan reached", () => {
    expect(ladder(112, 7, monday)).toEqual([
      { week: 1, starts: "2026-12-14", km: 112, opens: 60 },
    ]);
    // Seven runs add 11.3 km. No week adds more than 16 km (10 miles).
    expect(ladder(64, 7, monday)[1].km).toBe(75);
  });
});

describe("planKm", () => {
  it("gives Daniels' plans in kilometers", () => {
    expect(planKm(45)).toBeCloseTo(72.42, 2);
    expect(planKm(60)).toBeCloseTo(96.56, 2);
  });
});

describe("nextMonday", () => {
  it("keeps a Monday and moves other days forward", () => {
    expect(nextMonday(new Date(2026, 11, 14)).toISOString()).toMatch(
      /^2026-12-14/,
    );
    expect(nextMonday(new Date(2026, 11, 16)).toISOString()).toMatch(
      /^2026-12-21/,
    );
  });
});
