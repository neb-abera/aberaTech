// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import SiteTheme from "../../../../test/SiteTheme";
import { easyRun } from "../../core/__tests__/plan.fixture";
import type { Summary, WeightTrajectory } from "../../core/api";
import { localToday, type RunPlan, weekStart } from "../../core/runPlan";
import WeekAndTrends from "../WeekAndTrends";

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

const summary = {
  activityCount: 25,
  digest: {
    date: "2026-09-07",
    bottomLine: "Fix first: weight loss. On track: squat.",
    text: "abera.tech/fitness: Monday 2026-09-07\n\nBOTTOM LINE",
    lines: [],
  },
  highlights: [
    {
      kind: "weight-behind",
      headline: "Weight is flat, against a plan to lose 1.0 kg a week",
      evidence: "9 weigh-ins.",
      positive: false,
    },
    {
      kind: "strength-pr",
      headline: "Squat (Barbell): estimated one-rep max up 6%",
      evidence: "110.4 kg on 2026-09-02.",
      positive: true,
    },
  ],
  settings: { referenceHr: 150, planMinutesPerWeek: 160 },
  deficiencySpread: null,
  aerobicTrend: [
    { month: "2026-07", medianSecPerKm: 447, runs: 5, indoorRuns: 0 },
    {
      month: "2026-08",
      medianSecPerKm: 410,
      runs: 11,
      indoorRuns: 4,
      gradedRuns: 4,
    },
  ],
  dailyVolume: Array.from({ length: 28 }, (_, i) => ({
    date: `2026-08-${String(i + 1).padStart(2, "0")}`,
    minutes: i === 27 ? 45 : i === 20 ? 70 : 0,
  })),
  weeklyVolume: [{ weekStart: "2026-08-24", minutes: 45 }],
  durability: {
    acuteLoad: 5,
    chronicLoad: 5,
    acwr: 1,
    monotony: 1.3,
    weeklyStrain: 6,
    impactStreakDays: 1,
    restDaysLast7: 2,
    daysOfLog: 60,
    days: [{ date: "2026-08-28", load: 1, impact: true }],
    steps: [],
  },
  strengthTrend: [
    { date: "2026-08-19", exercise: "Bench Press (Barbell)", e1RmKg: 95 },
    { date: "2026-08-02", exercise: "Squat (Barbell)", e1RmKg: 104 },
    { date: "2026-09-02", exercise: "Squat (Barbell)", e1RmKg: 110.4 },
  ],
} as unknown as Summary;

/** Invented: 1.4 kg a week from 80 kg, against a plan of 1. */
const weight: WeightTrajectory = {
  reading: "Trend 77.2 kg, 72 kg about 18 December at 1.10 kg a week",
  notes: ["Two chances in three put it between then and then."],
  goalKg: 72,
  levelOn: "2026-11-15",
  levelKg: 77.2,
  weighIns: [
    { date: "2026-11-01", kg: 80 },
    { date: "2026-11-08", kg: 78.6 },
    { date: "2026-11-15", kg: 77.2 },
  ],
  paths: [
    {
      name: "Expected",
      kgPerWeek: 1.1,
      on: "2026-12-18",
      earliest: "2026-12-12",
      latest: "2026-12-27",
    },
    {
      name: "Plan",
      kgPerWeek: 1,
      on: "2026-12-22",
      earliest: null,
      latest: null,
    },
    {
      name: "Scale so far",
      kgPerWeek: 1.4,
      on: "2026-12-11",
      earliest: null,
      latest: null,
    },
  ],
  steps: [
    {
      label: "72 kg at the scale's rate",
      expression: "(77.2 − 72) ÷ 1.40",
      value: "3.7 weeks",
      citationId: null,
    },
  ],
};

const plan: RunPlan = { status: "unconfigured" };

describe("WeekAndTrends", () => {
  it("reads the minutes the Daniels plan asks for this week", () => {
    const runs = [easyRun(weekStart(localToday()), 50, 7)];
    render(
      <WeekAndTrends summary={summary} plan={{ status: "ready", runs }} />,
    );

    screen.getByRole("button", {
      name: /29 a week over 28, 50 planned this week, Sunday to Saturday/,
    });
  });

  it("says the bottom line first, then what to act on, then what is going well", () => {
    const { container } = render(
      <WeekAndTrends plan={plan} summary={summary} />,
    );

    expect(container.querySelector("p")?.textContent).toBe(
      "Fix first: weight loss. On track: squat.",
    );
    const lists = screen.getAllByRole("list");
    expect(lists.map((l) => l.getAttribute("aria-labelledby"))).toHaveLength(2);
    within(screen.getByRole("list", { name: "Act on" })).getByText(
      /Weight is flat/,
    );
    within(screen.getByRole("list", { name: "Going well" })).getByText(
      /Squat \(Barbell\)/,
    );
    expect(
      lists[0].compareDocumentPosition(lists[1]) &
        Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy();
  });

  it("keeps each trend closed with its number in view", () => {
    render(<WeekAndTrends plan={plan} summary={summary} />);

    const rows = screen
      .getAllByRole("button")
      .filter((b) => b.hasAttribute("aria-expanded"));
    expect(rows.map((r) => r.textContent)).toEqual([
      "Endurance 45 min in the last 7 days, 29 a week over 28",
      "Easy pace at 150 bpm 6:50/km in August, 11 runs",
      "Training load 1.00× the 4-week average, in the safe band",
      "Strength Squat (Barbell) 110.4 kg on 2026-09-02",
    ]);
    for (const row of rows) {
      expect(row.getAttribute("aria-expanded")).toBe("false");
    }
    expect(screen.queryByRole("img")).toBeNull();

    fireEvent.click(rows[1]);
    expect(rows[1].getAttribute("aria-expanded")).toBe("true");
    screen.getByText(/4 on an incline, read at their flat-equivalent pace/);
  });

  it("sets what he eats against his budget in one more closed line", () => {
    render(
      <WeekAndTrends
        plan={plan}
        summary={{
          ...summary,
          calories: {
            reading:
              "1,800 kcal a day eaten, 600 burned in exercise: on the budget of 1,200",
            notes: ["Averages of 7 logged days of 7.", "The scale agrees."],
            steps: [
              {
                label: "Food less exercise",
                expression: "1,800 − 600",
                value: "1,200 kcal a day",
                citationId: null,
              },
            ],
          },
        }}
      />,
    );

    const rows = screen
      .getAllByRole("button")
      .filter((b) => b.hasAttribute("aria-expanded"));
    expect(rows).toHaveLength(5);
    expect(rows[0].textContent).toBe(
      "Calories 1,800 kcal a day eaten, 600 burned in exercise: on the budget of 1,200",
    );
    expect(rows[0].getAttribute("aria-expanded")).toBe("false");
    expect(screen.queryByText("The scale agrees.")).toBeNull();

    fireEvent.click(rows[0]);
    screen.getByText("Averages of 7 logged days of 7.");
    screen.getByText("The scale agrees.");
    fireEvent.click(screen.getByRole("button", { name: /math/i }));
    screen.getByText("1,200 kcal a day");
  });

  it("says when the goal weight is reached in one closed line, with the paths under it", () => {
    render(<WeekAndTrends plan={plan} summary={{ ...summary, weight }} />);

    const rows = screen
      .getAllByRole("button")
      .filter((b) => b.hasAttribute("aria-expanded"));
    expect(rows).toHaveLength(5);
    expect(rows[0].textContent).toBe(
      "Weight Trend 77.2 kg, 72 kg about 18 December at 1.10 kg a week",
    );
    expect(screen.queryByRole("img")).toBeNull();

    fireEvent.click(rows[0]);
    const chart = screen.getByRole("img", {
      name: "Weight since 1 Nov, and three paths to 72 kg",
    });
    expect(chart.querySelectorAll("[data-weigh-in]")).toHaveLength(3);
    const labels = [...chart.querySelectorAll("text")].map(
      (t) => t.textContent,
    );
    expect(labels).toEqual(
      expect.arrayContaining([
        "Goal 72 kg",
        "Trend 77.2 kg on 15 Nov",
        "Scale 11 Dec",
        "Expected 18 Dec",
        "Plan 22 Dec",
      ]),
    );

    const table = within(
      screen.getByRole("table", { name: "When 72 kg is reached" }),
    );
    expect(table.getAllByRole("row").map((r) => r.textContent?.trim())).toEqual(
      [
        "Ratekg a week72 kg on",
        "Expected1.1018 Dec 2026",
        "Plan1.0022 Dec 2026",
        "Scale so far1.4011 Dec 2026",
      ],
    );
    screen.getByText("Two chances in three put it between then and then.");
    fireEvent.click(screen.getByRole("button", { name: /math/i }));
    screen.getByText("3.7 weeks");
  });

  it("names a rate that never reaches the goal and draws no path for it", () => {
    render(
      <WeekAndTrends
        plan={plan}
        summary={{
          ...summary,
          weight: {
            ...weight,
            paths: [
              { ...weight.paths[0], on: null, earliest: null, latest: null },
              weight.paths[1],
            ],
          },
        }}
      />,
    );
    fireEvent.click(screen.getAllByRole("button", { expanded: false })[0]);

    screen.getByRole("cell", { name: "Not reached" });
    const chart = screen.getByRole("img", { name: /one path to 72 kg/ });
    expect(chart.textContent).not.toContain("Expected");
    expect(chart.textContent).toContain("Plan 22 Dec");
  });

  it("draws nothing before the first weigh-in", () => {
    render(
      <WeekAndTrends
        plan={plan}
        summary={{
          ...summary,
          weight: {
            ...weight,
            reading: "No weigh-in since the plan began on 1 November",
            notes: [],
            levelOn: null,
            levelKg: null,
            weighIns: [],
            paths: [],
            steps: [],
          },
        }}
      />,
    );
    const row = screen.getByRole("button", {
      name: "Weight No weigh-in since the plan began on 1 November",
    });
    fireEvent.click(row);
    expect(screen.queryByRole("img")).toBeNull();
    expect(screen.queryByRole("table")).toBeNull();
  });

  it("shows no plan he never set and no second copy of his goals", () => {
    render(<WeekAndTrends plan={plan} summary={summary} />, {
      wrapper: SiteTheme,
    });
    for (const row of screen.getAllByRole("button")) fireEvent.click(row);

    expect(document.body.textContent).not.toMatch(/Evoke|160|goals/i);
  });

  it("copies the whole page as text", async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    vi.stubGlobal("navigator", { clipboard: { writeText } });
    render(<WeekAndTrends plan={plan} summary={summary} />);

    fireEvent.click(screen.getByRole("button", { name: "Copy as text" }));

    await waitFor(() => screen.getByRole("button", { name: "Copied" }));
    expect(writeText).toHaveBeenCalledWith(summary.digest?.text);
    vi.unstubAllGlobals();
  });

  it("asks for data when there is none", () => {
    render(
      <WeekAndTrends plan={plan} summary={{ ...summary, activityCount: 0 }} />,
    );
    screen.getByText(/No activities yet/);
  });
});
