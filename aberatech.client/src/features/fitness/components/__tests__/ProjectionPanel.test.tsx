// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { easyRun, twoWeeks } from "../../core/__tests__/plan.fixture";
import type { Summary } from "../../core/api";
import { addDays, localToday, type RunPlan } from "../../core/runPlan";
import ProjectionPanel from "../ProjectionPanel";

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

const summary = {
  settings: {
    startVdot: 41,
    vdotMeasuredOn: null,
    currentWeightKg: null,
    goalWeightKg: null,
    pastPeakWeightKg: null,
    maxWeightAdjustmentFraction: 0.1,
    availableHoursPerWeek: 7,
  },
  measuredDose: {
    runningHours: 1.5,
    easyHours: 1.5,
    thresholdHours: 0,
    intervalHours: 0,
    strengthHours: 1.2,
  },
  measuredDoseSteps: [],
} as unknown as Summary;

/** The plan three years on, so no day of it has passed. */
const ahead: RunPlan = {
  status: "ready",
  runs: twoWeeks.map((run) => ({
    ...run,
    date: addDays(run.date, 7 * 52 * 3),
  })),
};

/** The compliance each prediction request asked for, newest last. */
function stubPredictions(): () => string | null {
  const urls: string[] = [];
  vi.stubGlobal(
    "fetch",
    vi.fn().mockImplementation((url: string) => {
      urls.push(url);
      return new Promise(() => undefined);
    }),
  );
  return () => {
    const last = urls[urls.length - 1];
    return last
      ? new URL(last, "https://abera.tech").searchParams.get("compliance")
      : null;
  };
}

/** Picks an entry from the week dropdown. */
function pickWeek(name: RegExp) {
  fireEvent.mouseDown(screen.getByRole("combobox", { name: "Start from" }));
  fireEvent.click(screen.getByRole("option", { name }));
}

describe("ProjectionPanel compliance", () => {
  it("applies no compliance to a week stated as hours", async () => {
    const compliance = stubPredictions();
    render(
      <ProjectionPanel
        summary={summary}
        runPlan={ahead}
        onGoalsChanged={() => {}}
      />,
    );

    expect(screen.queryByText(/Compliance/)).toBeNull();
    // The request waits out a 250 ms debounce, slow on a loaded runner.
    await waitFor(() => expect(compliance()).toBe("1"), { timeout: 10000 });
  }, 15000);

  it("offers compliance for the Daniels plan, from 100%, and drops it on an edit", async () => {
    const compliance = stubPredictions();
    render(
      <ProjectionPanel
        summary={summary}
        runPlan={ahead}
        onGoalsChanged={() => {}}
      />,
    );

    pickWeek(/Daniels plan/);
    expect(screen.getByText(/Compliance/).textContent).toContain("100%");
    await waitFor(() => expect(compliance()).toBe("1"));

    const slider = screen.getByRole("slider", { name: "Compliance percent" });
    fireEvent.keyDown(slider, { key: "ArrowLeft" });
    expect(screen.getByText(/Compliance/).textContent).toContain("99%");
    await waitFor(() => expect(compliance()).toBe("0.99"));

    fireEvent.keyDown(
      screen.getByRole("slider", { name: "Weekly running hours" }),
      { key: "ArrowRight" },
    );
    expect(screen.queryByText(/Compliance/)).toBeNull();
    await waitFor(() => expect(compliance()).toBe("1"));
  });

  it("opens the Daniels plan on the compliance the log measures", async () => {
    const yesterday = addDays(localToday(), -1);
    const compliance = stubPredictions();
    render(
      <ProjectionPanel
        summary={{
          ...summary,
          dailyVolume: [{ date: yesterday, minutes: 45 }],
        }}
        runPlan={{ status: "ready", runs: [easyRun(yesterday, 60, 8)] }}
        onGoalsChanged={() => {}}
      />,
    );

    pickWeek(/Daniels plan/);

    expect(
      await screen.findByText(
        /your log holds 45 running and rucking minutes against the plan/,
      ),
    ).toBeTruthy();
    expect(screen.getByText(/Compliance/).textContent).toContain("75%");
    await waitFor(() => expect(compliance()).toBe("0.75"));
  });
});

describe("One forecast", () => {
  /** Every solve request's body, newest last. */
  function stubSolves() {
    const bodies: {
      scenario: {
        weeklyHours: number;
        strengthHours: number;
        distanceMeters: number;
      };
      solveFor: string | null;
      targetSeconds: number | null;
    }[] = [];
    vi.stubGlobal(
      "fetch",
      vi.fn().mockImplementation((url: string, init?: RequestInit) => {
        if (url.includes("/api/fitness/solve") && init?.body) {
          bodies.push(JSON.parse(String(init.body)));
        }
        return new Promise(() => undefined);
      }),
    );
    return bodies;
  }

  it("has one week, and the solver reads it", async () => {
    const bodies = stubSolves();
    render(
      <ProjectionPanel
        summary={summary}
        runPlan={ahead}
        onGoalsChanged={() => {}}
      />,
    );

    expect(
      screen.getAllByRole("combobox", { name: "Start from" }),
    ).toHaveLength(1);
    expect(
      screen.getByRole("combobox", { name: "Solve for" }).textContent,
    ).toBe("Race time");
    await waitFor(() => expect(bodies.length).toBeGreaterThan(0));
    expect(bodies[bodies.length - 1].scenario.weeklyHours).toBe(7);
    // The Goals tab week: 7 h saved, and the 1.2 h of lifting the log shows.
    expect(bodies[bodies.length - 1].scenario.strengthHours).toBe(1.2);
    expect(bodies[bodies.length - 1].scenario.distanceMeters).toBe(3200);
    expect(bodies[bodies.length - 1].solveFor).toBeNull();

    pickWeek(/^Daniels plan/);
    await waitFor(() =>
      expect(bodies[bodies.length - 1].scenario.weeklyHours).toBe(2.88),
    );
    // Daniels' plan holds no lifting, so the log's stays.
    expect(bodies[bodies.length - 1].scenario.strengthHours).toBe(1.2);
  });

  it("solves for the unknown picked, against the target", async () => {
    const bodies = stubSolves();
    render(
      <ProjectionPanel
        summary={summary}
        runPlan={ahead}
        onGoalsChanged={() => {}}
      />,
    );

    fireEvent.mouseDown(screen.getByRole("combobox", { name: "Solve for" }));
    fireEvent.click(screen.getByRole("option", { name: "Weekly hours" }));

    await waitFor(() =>
      expect(bodies[bodies.length - 1]?.solveFor).toBe("WeeklyHours"),
    );
    expect(bodies[bodies.length - 1].targetSeconds).toBe(570);
    expect(screen.getByText(/Weekly hours is the unknown/)).toBeTruthy();
  });
});

describe("Model factors on the forecast", () => {
  it("sit on the Forecast, beside what they change, and name what is off", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn().mockImplementation((url: string) =>
        url.includes("/api/fitness/factors")
          ? Promise.resolve(
              Response.json([
                {
                  id: "trainability",
                  name: "Genetic trainability",
                  effect: "How much fitness a week buys you.",
                  whenOff: "Near the average.",
                  source: "HERITAGE (1999)",
                  sourceUrl: null,
                  on: false,
                },
              ]),
            )
          : new Promise(() => undefined),
      ),
    );
    render(
      <ProjectionPanel
        summary={summary}
        runPlan={ahead}
        onGoalsChanged={() => {}}
      />,
    );

    expect(await screen.findByText("off: Genetic trainability")).toBeTruthy();
  });
});
