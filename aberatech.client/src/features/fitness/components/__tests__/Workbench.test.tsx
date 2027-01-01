// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { FactorName, SolveResult } from "../../core/api";
import { weekText } from "../../core/format";
import { NumberInput } from "../NumberInput";
import {
  Answer,
  factorLabel,
  plotAxes,
  UNKNOWNS,
  type WorkbenchState,
} from "../Workbench";

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

describe("NumberInput", () => {
  it("can be cleared and retyped, and only a value in range is kept", () => {
    const commits: number[] = [];
    render(
      <NumberInput
        label="Hours"
        value={0}
        min={0}
        max={40}
        step={0.5}
        onCommit={(v) => commits.push(v)}
      />,
    );
    const box = screen.getByLabelText("Hours") as HTMLInputElement;
    fireEvent.focus(box);
    fireEvent.change(box, { target: { value: "" } });
    expect(box.value).toBe("");
    fireEvent.change(box, { target: { value: "9" } });
    expect(box.value).toBe("9");
    fireEvent.change(box, { target: { value: "99" } });
    expect(commits).toEqual([9]);
  });
});

describe("factorLabel", () => {
  it("gives each factor the name its menu shows", () => {
    expect(factorLabel("RaceMassKg")).toBe("Race weight");
    expect(factorLabel("Months")).toBe("Date");
    for (const { key, label } of UNKNOWNS) {
      if (key !== "RaceTime") expect(factorLabel(key)).toBe(label);
    }
  });

  it("gives no factor the chart can draw its name in the code", () => {
    const axes = plotAxes("RaceTime", "WeeklyHours", "Months", true);
    for (const { key } of [...axes.acrossOptions, ...axes.downOptions]) {
      expect(factorLabel(key as FactorName), key).not.toMatch(/[a-z][A-Z]/);
    }
  });
});

describe("plotAxes", () => {
  const keys = (options: { key: string }[]) => options.map((o) => o.key);

  it("shows in each box the axis the chart draws", () => {
    // Solving for hours with the defaults: hours cannot be an axis, so
    // months move across and race weight down.
    const axes = plotAxes("WeeklyHours", "WeeklyHours", "Months", true);
    expect(axes.across).toBe("Months");
    expect(axes.down).toBe("RaceMassKg");
    expect(keys(axes.acrossOptions)).toContain(axes.across);
    expect(keys(axes.downOptions)).toContain(axes.down);
  });

  it("never offers the solved factor or the other axis", () => {
    const axes = plotAxes("WeeklyHours", "Months", "RaceMassKg", true);
    expect(keys(axes.acrossOptions)).toEqual(["Months", "StrengthHours"]);
    expect(keys(axes.downOptions)).toEqual(["RaceMassKg", "StrengthHours"]);
  });

  it("leaves race weight out when no weight is recorded", () => {
    const axes = plotAxes("RaceTime", "WeeklyHours", "RaceMassKg", false);
    expect(axes.down).toBe("Months");
    expect(keys(axes.downOptions)).not.toContain("RaceMassKg");
  });
});

describe("Answer", () => {
  const state: WorkbenchState = {
    distanceMeters: 3200,
    months: 24,
    weeklyHours: 12,
    compliance: 1,
    raceMassKg: null,
    strengthHours: 2.3,
    targetSeconds: 570,
    startHours: null,
    rampPercent: 0,
  };
  const result = {
    predicted: {
      median: 642,
      low: 594,
      high: 699,
      impossible: 0,
      alreadyMet: 0,
    },
    solveFor: "Months",
    solved: {
      median: 40.5,
      low: 21,
      high: 87.2,
      impossible: 0.84,
      alreadyMet: 0,
    },
    probability: 0.03,
    sensitivities: [],
    fan: [],
    model: { draws: 240, steps: [], parameters: [] },
    steps: [],
  } as unknown as SolveResult;

  it("solving for the date says how many runs ever get there and quotes no time", () => {
    // Neb, 2026-12-22: the date read as certain beside "No answer in 84% of
    // draws", and a time at a hidden 24 months sat under it.
    render(
      <Answer
        result={result}
        state={state}
        unknown="Months"
        currentMassKg={null}
        onLock={() => {}}
        locked={false}
      />,
    );
    const text = document.body.textContent ?? "";
    expect(text).toContain("16% of model runs reach it");
    expect(text).toContain(
      "At 12.0 h/week of running and 2.3 h of lifting, 16% of the model's 240 runs",
    );
    expect(text).toContain("of the model's 240 runs ever reach 3200 m in 9:30");
    expect(text).toContain("In those runs the middle date is");
    expect(text).not.toContain("10:42");
    expect(text).not.toContain("in 24 months");
    expect(text).not.toContain("Chance at these settings");
    expect(text).not.toContain("80% range");
  });

  it("solving for the time keeps the time and its range", () => {
    render(
      <Answer
        result={{ ...result, solveFor: null, solved: null }}
        state={state}
        unknown="RaceTime"
        currentMassKg={null}
        onLock={() => {}}
        locked={false}
      />,
    );
    const text = document.body.textContent ?? "";
    expect(text).toContain("10:42");
    expect(text).toContain("80% range 9:54 to 11:39");
    expect(text).toContain(
      "2.3 h of lifting, the model puts your 3200 m at 10:42",
    );
  });
});

describe("weekText", () => {
  it("names running, lifting, and each machine with what it counts as", () => {
    // Neb, 2026-12-22: the answer named running and strength only, while the
    // model also counted his bike and ski erg time.
    expect(
      weekText(12, 2.3, [
        { sport: "cycle", label: "bike", hours: 0.42, runningHours: 0.21 },
        { sport: "ski", label: "ski erg", hours: 0.21, runningHours: 0.084 },
      ]),
    ).toBe(
      "At 12.0 h/week of running, 2.3 h of lifting, and 0.6 h of other cardio (0.4 h bike, 0.2 h ski erg, counted as 0.3 h of running)",
    );
  });

  it("leaves cardio out when the log holds none", () => {
    expect(weekText(12, 2.3, [])).toBe(
      "At 12.0 h/week of running and 2.3 h of lifting",
    );
  });
});
