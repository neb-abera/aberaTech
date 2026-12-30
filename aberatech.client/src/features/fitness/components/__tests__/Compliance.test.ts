import { describe, expect, it } from "vitest";
import { easyRun } from "../../core/__tests__/plan.fixture";
import { measureCompliance } from "../../core/compliance";

describe("measureCompliance", () => {
  const plan = [
    easyRun("2026-11-02", 30, 4),
    easyRun("2026-11-04", 45, 6),
    easyRun("2026-11-07", 70, 10, "Long run"),
    { ...easyRun("2026-11-08", 0, 0, "Track"), minutes: null },
    easyRun("2026-11-13", 50, 7),
  ];

  it("counts the plan's minutes through yesterday", () => {
    const daily = [
      { date: "2026-11-01", minutes: 60 },
      { date: "2026-11-02", minutes: 30 },
      { date: "2026-11-04", minutes: 40 },
      { date: "2026-11-09", minutes: 20 },
      { date: "2026-11-13", minutes: 50 },
    ];
    const measured = measureCompliance(plan, daily, "2026-11-13");
    expect(measured).toEqual({
      share: 90 / 145,
      loggedMinutes: 90,
      plannedMinutes: 145,
      from: "2026-11-02",
      through: "2026-11-12",
    });
  });

  it("caps at 100% and waits for a planned day to pass", () => {
    expect(
      measureCompliance(
        plan,
        [{ date: "2026-11-02", minutes: 500 }],
        "2026-11-03",
      )?.share,
    ).toBe(1);
    expect(measureCompliance(plan, [], "2026-11-02")).toBeNull();
  });
});
