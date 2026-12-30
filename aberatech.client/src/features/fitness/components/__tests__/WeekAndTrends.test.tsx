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
import { easyRun } from "../../core/__tests__/plan.fixture";
import type { Summary } from "../../core/api";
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

  it("shows no plan he never set and no second copy of his goals", () => {
    render(<WeekAndTrends plan={plan} summary={summary} />);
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
