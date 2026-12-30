// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type {
  FiledRow,
  Filing,
  FilingPlanRequest,
  GoalForecast,
} from "../../core/api";
import { changeText, FiledBlock, FilingLine } from "../FiledPredictions";
import { formatGoalValue } from "../GoalsPanel";

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

const row: FiledRow = {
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
  low: 588.2,
  high: 640,
  probability: 0.02,
  reachOn: null,
  method: "trajectory",
  evidence: "",
  model: null,
  dataThrough: "2026-12-21",
  hoursToReach: 11.9,
};

function filing(partial: Partial<Filing> = {}): Filing {
  return {
    id: "f1",
    filedAt: "2026-12-22T23:00:00Z",
    filedOn: "2026-12-22",
    notionUrl: null,
    filing: {
      version: 1,
      filedAt: "2026-12-22T23:00:00Z",
      filedOn: "2026-12-22",
      weeklyHours: 7,
      weekBasis: "",
      dueOn: "2028-12-31",
      factorsOff: [],
      workoutsThrough: "2026-12-21",
      raceWeightNote: null,
      rows: [row],
      plan: {
        name: "Daniels' 45-mile 1,500 m to 2-mile plan",
        startHours: 3.4,
        targetHours: 7.9,
        rampPerWeek: 0.035,
        startMiles: 19,
        targetMiles: 45,
        weightBasis: "the weight plan's weight on each date",
        checkpoints: [
          {
            on: "2027-06-14",
            stage: "End of the mileage build, 72 km a week",
            vdot: 52.2,
            vdotLow: 49.9,
            vdotHigh: 54.6,
            seconds3200: 716,
            fast3200: 691,
            slow3200: 754,
            weightLb: 158.2,
          },
        ],
      },
      notFiled: [],
    },
    results: [
      {
        key: "run-3200m",
        status: "pending",
        actual: null,
        actualOn: null,
        actualSource: null,
        error: null,
        inside: null,
        met: null,
      },
      {
        key: "plan:2027-06-14",
        status: "pending",
        actual: null,
        actualOn: null,
        actualSource: null,
        error: null,
        inside: null,
        met: null,
      },
    ],
    score: { scored: 0, total: 2, held: 0, brier: null },
    ...partial,
  };
}

const live = (projected: number) => ({ projected }) as unknown as GoalForecast;

describe("FiledBlock", () => {
  it("shows the filed value, its middle 80%, the chance, and how it will be scored", () => {
    render(
      <FiledBlock
        filing={filing()}
        row={row}
        live={live(612)}
        format={formatGoalValue}
      />,
    );
    const block = screen.getByTestId("filed-block");
    expect(block.textContent).toContain(
      "Filed Tue, Dec 22, 2026, read only. 10:12 on Mon, Dec 22, 2031, middle 80% 9:48 to 10:40.",
    );
    expect(block.textContent).toContain("Chance of 9:30: 2%.");
    // Nothing about scoring until a race or test has checked it.
    expect(block.textContent).not.toContain("test");
    expect(block.textContent).not.toContain("live forecast");
  });

  it("says how far the live forecast has moved since the filing", () => {
    render(
      <FiledBlock
        filing={filing()}
        row={row}
        live={live(605)}
        format={formatGoalValue}
      />,
    );
    expect(screen.getByTestId("filed-block").textContent).toContain(
      "The live forecast is now 10:05, 7 s faster.",
    );
  });

  it("scores the goal by the named test near its date", () => {
    const scored = filing({
      results: [
        {
          key: "run-3200m",
          status: "scored",
          actual: 598,
          actualOn: "2031-12-20",
          actualSource: "time trial",
          error: -14,
          inside: true,
          met: false,
        },
      ],
    });
    render(
      <FiledBlock
        filing={scored}
        row={row}
        live={live(612)}
        format={formatGoalValue}
      />,
    );
    expect(screen.getByTestId("filed-block").textContent).toContain(
      "Scored by time trial on Sat, Dec 20, 2031: 9:58, 14 s faster than filed, inside the range.",
    );
  });

  it("lists the plan's checkpoints under the lifetime goal alone", () => {
    const { unmount } = render(
      <FiledBlock
        filing={filing()}
        row={row}
        live={live(612)}
        format={formatGoalValue}
      />,
    );
    const table = screen.getByRole("table", { name: "Filed plan checkpoints" });
    expect(table.textContent).toContain("11:56");
    expect(table.textContent).toContain("11:31 to 12:34");
    expect(table.textContent).toContain("52.2");
    // Each date names its weight, so two readings of one date are told apart.
    expect(table.textContent).toContain("The week reaches 72 km, at 71.8 kg");
    expect(table.textContent).not.toMatch(/Pending|Result/);
    // Distances in kilometers: 19 and 45 miles a week.
    expect(screen.getByTestId("filed-block").textContent).toContain(
      "1,500 m to 2-mile plan. The week rises from 31 to 72 km",
    );
    expect(screen.getByTestId("filed-block").textContent).not.toMatch(
      /mileage build/,
    );
    unmount();

    render(
      <FiledBlock
        filing={filing()}
        row={{ ...row, tier: "secondary" }}
        live={live(612)}
        format={formatGoalValue}
      />,
    );
    expect(
      screen.queryByRole("table", { name: "Filed plan checkpoints" }),
    ).toBeNull();
  });
});

describe("FilingLine", () => {
  const plan: FilingPlanRequest = {
    name: "Daniels' 45-mile 1,500 m to 2-mile plan",
    startHours: 3.4,
    targetHours: 7.9,
    startMiles: 19,
    targetMiles: 45,
    buildEndsOn: "2027-06-14",
    planEndsOn: "2027-11-28",
  };

  it("files today's predictions with the plan, in one tap", async () => {
    const made = filing();
    const spy = vi.spyOn(globalThis, "fetch").mockResolvedValue(
      new Response(JSON.stringify(made), {
        headers: { "Content-Type": "application/json" },
      }),
    );
    const onFiled = vi.fn();
    render(
      <FilingLine
        filing={null}
        live={new Map()}
        plan={plan}
        onFiled={onFiled}
      />,
    );

    fireEvent.click(screen.getByRole("button", { name: "File predictions" }));
    await vi.waitFor(() => expect(onFiled).toHaveBeenCalledWith(made));
    // The tap answers: the line says when it filed.
    expect(screen.getByTestId("filing-line").textContent).toMatch(
      /Filed at \d{1,2}:\d{2} (AM|PM)\./,
    );
    expect(spy).toHaveBeenCalledWith(
      "/api/fitness/predictions/filings",
      expect.objectContaining({
        method: "POST",
        body: JSON.stringify({ plan, weeklyHours: plan.targetHours }),
      }),
    );
  });

  it("sums up the filing and what has moved since", () => {
    render(
      <FilingLine
        filing={filing()}
        live={new Map([["run-3200m", live(600)]])}
        plan={plan}
        onFiled={() => {}}
      />,
    );
    expect(screen.getByTestId("filing-line").textContent).toContain(
      "Filed predictions Tue, Dec 22, 2026: 1 running goal, 0 other goals, and the plan. 0 of 2 scored. The live forecast has moved on 1 of them since.",
    );
    expect(screen.getByRole("button", { name: "File again" })).toBeTruthy();
  });
});

describe("changeText", () => {
  it("says a time as faster or slower and anything else as higher or lower", () => {
    expect(changeText("s", -7, formatGoalValue)).toBe("7 s faster");
    expect(changeText("s", 75, formatGoalValue)).toBe("1:15 slower");
    expect(changeText("lb", 3, formatGoalValue)).toBe("1.4 kg higher");
  });
});
