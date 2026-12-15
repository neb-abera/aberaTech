import { describe, expect, it } from "vitest";
import { buildWeek, ladder, layout, nextMonday } from "../buildWeek";

const easy: [number, number] = [600, 660]; // 10:00 to 11:00 a mile
const monday = new Date(Date.UTC(2026, 11, 14));

describe("buildWeek", () => {
  it("puts 30% of a 20-mile week in the long run and splits the rest", () => {
    const plan = buildWeek({ miles: 20, runs: 5, easy, start: monday });
    expect(plan.longMiles).toBeCloseTo(6, 6);
    expect(plan.otherMiles).toBeCloseTo(3.5, 6);
    expect(plan.otherMinutes).toBeCloseTo(36.75, 6);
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
    const total = plan.days.reduce((sum, d) => sum + d.miles, 0);
    expect(total).toBeCloseTo(20, 6);
  });

  it("uses 25% above 40 miles and stops the long run at 150 minutes", () => {
    const plan = buildWeek({ miles: 100, runs: 7, easy, start: monday });
    expect(plan.longShare).toBe(0.25);
    expect(plan.longCapped).toBe(true);
    expect((plan.longMiles * 630) / 60).toBeCloseTo(150, 6);
  });

  it("flags runs under 30 minutes", () => {
    const plan = buildWeek({ miles: 10, runs: 7, easy, start: monday });
    expect(plan.shortRuns).toBe(true);
  });

  it("gives Mod as Easy less 20 to 30 seconds a mile", () => {
    const plan = buildWeek({ miles: 20, runs: 5, easy, start: monday });
    expect(plan.modSecPerMile).toEqual([600, 610]);
  });

  it("refuses a week out of range", () => {
    expect(() => buildWeek({ miles: 2, runs: 5, easy, start: monday })).toThrow(
      "Miles a week",
    );
    expect(() => layout(2)).toThrow("Runs a week");
  });
});

describe("ladder", () => {
  it("adds one mile per run every 4 weeks and marks 45 and 60", () => {
    const steps = ladder(20, 5, monday);
    expect(steps.map((s) => s.miles)).toEqual([
      20, 25, 30, 35, 40, 45, 50, 55, 60,
    ]);
    expect(steps.map((s) => s.week)).toEqual([1, 5, 9, 13, 17, 21, 25, 29, 33]);
    expect(steps[5]).toMatchObject({ starts: "2027-05-03", opens: 45 });
    expect(steps[8]).toMatchObject({ starts: "2027-07-26", opens: 60 });
    expect(steps.filter((s) => s.opens !== null)).toHaveLength(2);
  });

  it("steps at most 10 miles and names the highest plan reached", () => {
    expect(ladder(70, 7, monday)).toEqual([
      { week: 1, starts: "2026-12-14", miles: 70, opens: 60 },
    ]);
    expect(ladder(40, 7, monday)[1].miles).toBe(47);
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
