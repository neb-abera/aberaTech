// @vitest-environment jsdom
import {
  act,
  cleanup,
  fireEvent,
  render,
  screen,
  within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { GoalRow, GoalSection, Goals } from "../../core/api";
import GoalsPanel, {
  agoWords,
  daysSince,
  dueSentence,
  forecastDataLine,
  forecastModelLine,
  formatGoalValue,
  goalTag,
  latestDetail,
  reachLine,
  splitByRows,
  standardLabel,
  TERMS,
  tagDetail,
} from "../GoalsPanel";

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

function row(
  partial: Partial<GoalRow> & Pick<GoalRow, "row" | "label">,
): GoalRow {
  return {
    metric: "m",
    unit: "reps",
    lowerIsBetter: false,
    baseline: null,
    baselineText: null,
    goal: null,
    goalColumn: "F",
    current: null,
    met: null,
    pointsNow: null,
    pointsGoal: null,
    forecast: null,
    note: null,
    ...partial,
  };
}

const sections: GoalSection[] = [
  {
    name: "Run calculator",
    test: null,
    pointsNow: null,
    pointsGoal: null,
    pointsMax: null,
    scoringNote: null,
    rows: [
      row({
        row: 4,
        label: "10 mile run",
        unit: "s",
        lowerIsBetter: true,
        goal: 4254,
        note: "2027 goal inferred from the 5-mile",
        forecast: {
          probability: 0.42,
          projected: 4400,
          method: "trajectory",
          evidence: "Needs VDOT 48.1.",
          hoursToReach: 8.5,
          dueOn: "2027-12-31",
          reachOn: "2028-03-14",
          readyOn: "2028-09-01",
          steps: [
            {
              label: "Needed",
              expression: "4254 s over 10 miles",
              value: "VDOT 48.1",
              citationId: null,
            },
          ],
          dataThrough: "2026-11-05",
          needsData:
            "a new time trial, because the VDOT anchor of 2026-04-17 is 203 days old",
        },
      }),
    ],
  },
  {
    name: "Army Fitness Test",
    test: "aft",
    pointsNow: 420,
    pointsGoal: 500,
    pointsMax: 500,
    scoringNote: "Army Fitness Test tables, men, age band 32-36.",
    rows: [
      row({
        row: 8,
        label: "HR pushups",
        goal: 62,
        pointsNow: 87,
        pointsGoal: 100,
        current: {
          metric: "hand-release-push-ups",
          value: 40,
          basis: "Measured",
          evidence: "AFT of 2026-04-17",
          on: "2026-04-17",
        },
      }),
    ],
  },
  {
    name: "FBI Physical Fitness Test",
    test: "fbi",
    pointsNow: null,
    pointsGoal: 37,
    pointsMax: 40,
    scoringNote: null,
    rows: [
      row({ row: 14, label: "Push-ups", goal: 80, pointsGoal: 10 }),
      row({
        row: 13,
        label: "300m sprint",
        unit: "s",
        lowerIsBetter: true,
        goal: 40.9,
        pointsGoal: 10,
        note: "2027 goal set to the FBI PFT maximum",
      }),
    ],
  },
];

function serve(goals: Goals) {
  // A fresh body each call: a response is read once. No filing yet.
  vi.spyOn(globalThis, "fetch").mockImplementation(
    async (input) =>
      new Response(
        JSON.stringify(
          String(input).startsWith("/api/fitness/predictions/filings")
            ? []
            : goals,
        ),
        { headers: { "Content-Type": "application/json" } },
      ),
  );
}

const connected: Goals = {
  source: {
    origin: "OneDrive",
    configured: true,
    connected: true,
    readAt: "2026-11-03T09:00:00Z",
    modified: "2026-11-02T20:00:00Z",
    error: null,
    sheetName: "goals",
  },
  dueOn: "2027-12-31",
  weeklyHours: 7,
  weekBasis: "the hours a week the profile says you can train",
  sections,
  modeledAt: "2026-11-06T09:30:00Z",
  workoutsThrough: "2026-11-05",
};

describe("GoalsPanel", () => {
  it("draws no goal until the filed predictions are read", async () => {
    serve(connected);
    const answer = vi.mocked(globalThis.fetch).getMockImplementation();
    let release = () => {};
    const held = new Promise<void>((done) => {
      release = done;
    });
    vi.mocked(globalThis.fetch).mockImplementation(async (input, init) => {
      if (String(input).startsWith("/api/fitness/predictions/filings"))
        await held;
      return answer?.(input, init) as Promise<Response>;
    });
    render(<GoalsPanel />);

    // Long enough for the goals to arrive and be drawn.
    await act(() => new Promise((done) => setTimeout(done, 50)));
    expect(screen.queryByText(/No prediction filed yet/)).toBeNull();
    expect(screen.queryByTestId("modeled-at")).toBeNull();
    expect(screen.getByLabelText("Loading the goals")).toBeTruthy();

    release();
    expect(await screen.findByText(/No prediction filed yet/)).toBeTruthy();
    expect(screen.getByTestId("modeled-at")).toBeTruthy();
  });

  it("draws the goals after 10 seconds when the filed predictions never answer", async () => {
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout"] });
    try {
      serve(connected);
      const answer = vi.mocked(globalThis.fetch).getMockImplementation();
      vi.mocked(globalThis.fetch).mockImplementation((input, init) =>
        String(input).startsWith("/api/fitness/predictions/filings")
          ? new Promise<Response>(() => {})
          : (answer?.(input, init) as Promise<Response>),
      );
      render(<GoalsPanel />);

      await act(() => vi.advanceTimersByTimeAsync(9_900));
      expect(screen.queryByTestId("modeled-at")).toBeNull();
      await act(() => vi.advanceTimersByTimeAsync(200));
      expect(screen.getByTestId("modeled-at")).toBeTruthy();
      expect(
        screen.getByText(
          "The filed predictions did not load: no answer in 10 seconds",
        ),
      ).toBeTruthy();
    } finally {
      vi.useRealTimers();
    }
  });

  it("says the filed predictions did not load, and reads them again", async () => {
    serve(connected);
    const answer = vi.mocked(globalThis.fetch).getMockImplementation();
    let down = true;
    vi.mocked(globalThis.fetch).mockImplementation(async (input, init) =>
      down && String(input).startsWith("/api/fitness/predictions/filings")
        ? new Response("", { status: 503 })
        : (answer?.(input, init) as Promise<Response>),
    );
    render(<GoalsPanel />);

    expect(
      await screen.findByText(/The filed predictions did not load/),
    ).toBeTruthy();
    expect(screen.getByTestId("modeled-at")).toBeTruthy();
    expect(screen.queryByText(/No prediction filed yet/)).toBeNull();
    // A goal's own page does not call it unfiled either.
    fireEvent.click(screen.getByRole("button", { name: "10 mile run" }));
    expect(screen.queryByText(/Not filed yet/)).toBeNull();

    down = false;
    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
    expect(await screen.findByText(/No prediction filed yet/)).toBeTruthy();
    expect(screen.queryByText(/did not load/)).toBeNull();
  });

  it("says when the forecasts were modeled and which forecasts need more data", async () => {
    serve(connected);
    render(<GoalsPanel />);

    const modeled = await screen.findByTestId("modeled-at");
    expect(modeled.textContent).toMatch(
      /^Modeled Nov 6, 2026, \d{2}:\d{2} (AM|PM) from workouts through Nov 5, 2026\.$/,
    );

    const needs = screen.getByLabelText(
      "Needs more data: a new time trial, because the VDOT anchor of 2026-04-17 is 203 days old.",
    );
    expect(needs.dataset.testid).toBe("needs-data");

    fireEvent.click(screen.getByRole("button", { name: /^Forecast for/ }));
    expect(screen.getByTestId("forecast-data").textContent).toBe(
      "Data through Nov 5, 2026. Needs more data: a new time trial, because the VDOT anchor of 2026-04-17 is 203 days old.",
    );
  });

  it("names the race weight and warns when it is past the research", async () => {
    serve({
      ...connected,
      raceWeightNote:
        "Running goals are forecast at 149.0 lb, 10% body fat with today's lean mass held, lighter than your 158 lb goal weight. Past the research: 149.0 lb is 15.5% under today's 176.4 lb.",
    });
    render(<GoalsPanel />);

    const note = await screen.findByTestId("race-weight-note");
    expect(note.textContent).toContain(
      "Running goals are forecast at 149.0 lb",
    );
    expect(note.className).toContain("Warning");
  });

  it("shows no race weight note when the goals are raced at today's weight", async () => {
    serve(connected);
    render(<GoalsPanel />);

    await screen.findByTestId("modeled-at");
    expect(screen.queryByTestId("race-weight-note")).toBeNull();
  });

  it("shows no needs-data mark on a forecast whose data are enough", async () => {
    const enough = structuredClone(connected);
    const forecast = enough.sections[0].rows[0].forecast;
    if (forecast) forecast.needsData = null;
    serve(enough);
    render(<GoalsPanel />);

    await screen.findByTestId("modeled-at");
    expect(screen.queryByTestId("needs-data")).toBeNull();
  });

  it("shows each section of the workbook in its order, tests with their points", async () => {
    serve(connected);
    render(<GoalsPanel />);

    const headings = await screen.findAllByRole("heading", { level: 2 });
    expect(headings.map((h) => h.textContent)).toEqual([
      "Run calculator",
      "Army Fitness Test",
      "FBI Physical Fitness Test",
    ]);

    const aft = screen.getByRole("region", { name: "Army Fitness Test" });
    expect(within(aft).getByTestId("points-now").textContent).toBe("420");
    expect(within(aft).getByText(/goal 500 of 500 pts/)).toBeTruthy();
    expect(within(aft).getByText("HR pushups")).toBeTruthy();
    expect(
      within(aft).getByRole("columnheader", { name: "Latest" }),
    ).toBeTruthy();
    expect(within(aft).getByTestId("latest-age").textContent?.trim()).toMatch(
      /^(today|\d+ (day|week|month|year)s? ago)$/,
    );
    expect(
      within(aft).getByLabelText(
        /^40 reps, Measured Apr 17, 2026 \(\d+ days ago\): AFT of 2026-04-17\.$/,
      ),
    ).toBeTruthy();
    expect(within(aft).queryByText("Push-ups")).toBeNull();

    const fbi = screen.getByRole("region", {
      name: "FBI Physical Fitness Test",
    });
    expect(within(fbi).getByText("Push-ups")).toBeTruthy();
    expect(within(fbi).getByText("n/a")).toBeTruthy();
  });

  it("tags an inferred goal and an FBI maximum from the athlete's own note", async () => {
    serve(connected);
    render(<GoalsPanel />);

    expect(await screen.findByText("inferred")).toBeTruthy();
    expect(screen.getByText("FBI max")).toBeTruthy();
    expect(screen.getByText("1:10:54")).toBeTruthy();
    expect(screen.getByText("0:40.9")).toBeTruthy();
  });

  it("opens a forecast to its arithmetic and the sheet row it came from", async () => {
    serve(connected);
    render(<GoalsPanel />);

    const button = await screen.findByRole("button", {
      name: "Forecast for 10 mile run",
    });
    expect(button.getAttribute("aria-expanded")).toBe("false");
    fireEvent.click(button);

    expect(button.getAttribute("aria-expanded")).toBe("true");
    expect(await screen.findByText("Needs VDOT 48.1.")).toBeTruthy();
    // The numbers lead: the due date, the projection, the chance of the goal,
    // and the reach date.
    const forecastBlock = screen.getByRole("region", { name: "Forecast" });
    expect(forecastBlock.textContent).toMatch(
      /By Dec 31, 20271:13:20projectedChance42%of 1:10:54Reaches goalMar 14, 202880% by Sep 1, 2028/,
    );
    expect(screen.getByTestId("forecast-reach").textContent).toBe(
      "Projected to reach 1:10:54 on Tue, Mar 14, 2028. An 80% chance comes on Fri, Sep 1, 2028.",
    );
    // The arithmetic is one click further.
    fireEvent.click(screen.getByText("Show the arithmetic"));
    expect(await screen.findByText("4254 s over 10 miles")).toBeTruthy();
  });

  it("says when a projection never reaches the goal", () => {
    const base = connected.sections
      .flatMap((section) => section.rows)
      .find((r) => r.label === "10 mile run") as GoalRow;
    const forecast = {
      ...(base.forecast as NonNullable<typeof base.forecast>),
      method: "progression" as const,
      reachOn: null,
    };
    expect(reachLine({ ...base, met: false }, forecast)).toBe(
      "The average curve does not reach 1:10:54 within 10 years. It is the mean of many people, and it sets no ceiling on you. The arithmetic below shows the rate assumed.",
    );
    expect(reachLine({ ...base, met: true }, forecast)).toBe(
      "You hold 1:10:54 today.",
    );
    expect(reachLine(base, { ...forecast, probability: null })).toBeNull();
  });

  it("names where the due date comes from and that the lifetime goal has none", () => {
    const withLifetime: Goals = {
      ...connected,
      dueOn: "2028-12-31",
      dueSource: "settings",
      lifetimeHorizonYears: 5,
      sections: [
        {
          ...connected.sections[0],
          rows: [{ ...connected.sections[0].rows[0], lifetime: true }],
        },
        ...connected.sections.slice(1),
      ],
    };
    expect(dueSentence(withLifetime)).toBe(
      "Every goal but the lifetime goal is due Sun, Dec 31, 2028, the date set at the right. The lifetime goal has no due date and is read over 5 years. Goals are",
    );
    expect(dueSentence({ ...connected, dueSource: "sheet" })).toBe(
      "Every goal is due Fri, Dec 31, 2027, the year in your sheet's column F header. Goals are",
    );
  });

  it("saves the due date alone and reads the goals again", async () => {
    const fetchSpy = vi
      .spyOn(globalThis, "fetch")
      .mockImplementation(async (input) =>
        String(input).startsWith("/api/fitness/settings/goals-due")
          ? new Response(null, { status: 204 })
          : new Response(JSON.stringify(connected), {
              headers: { "Content-Type": "application/json" },
            }),
      );
    render(<GoalsPanel />);
    const input = await screen.findByLabelText("Goals due");
    fireEvent.change(input, { target: { value: "2028-12-31" } });
    fireEvent.click(
      screen.getByRole("button", { name: "Save the goals due date" }),
    );
    await vi.waitFor(() =>
      expect(fetchSpy).toHaveBeenCalledWith(
        "/api/fitness/settings/goals-due",
        expect.objectContaining({
          method: "PUT",
          body: JSON.stringify({ dueOn: "2028-12-31" }),
        }),
      ),
    );
    await vi.waitFor(() =>
      expect(
        fetchSpy.mock.calls.filter(([url]) =>
          String(url).startsWith("/api/fitness/goals"),
        ).length,
      ).toBe(2),
    );
  });

  it("reads a lifetime goal's forecast as a waypoint with no due date", () => {
    const base = connected.sections
      .flatMap((section) => section.rows)
      .find((r) => r.label === "10 mile run") as GoalRow;
    const lifetime = {
      ...base,
      label: "3200 m run",
      goal: 570,
      note: null,
      lifetime: true,
      goalColumn: "D" as const,
    };
    const forecast = {
      ...(base.forecast as NonNullable<typeof base.forecast>),
      probability: 0.02,
      reachOn: null,
      plateau: 627,
      hoursToReach: 12.25,
    };
    expect(goalTag(lifetime)).toBe("lifetime");
    // Neb, 2026-12-22: "peaks short" did not say whether 9:30 is out of
    // reach. The line names where this week levels off and what reaches it.
    expect(reachLine({ ...lifetime, met: false }, forecast)).toBe(
      "A lifetime goal, with no due date. At this week it levels off at 10:27. 12.3 h a week reaches 9:30 within 5 years.",
    );
    expect(
      reachLine(
        { ...lifetime, met: false },
        { ...forecast, hoursToReach: null },
      ),
    ).toBe(
      "A lifetime goal, with no due date. At this week it levels off at 10:27. No week the model allows reaches 9:30 within 5 years.",
    );
    expect(
      reachLine(
        { ...lifetime, met: false },
        { ...forecast, reachOn: "2034-06-01", readyOn: null },
      ),
    ).toBe(
      "A lifetime goal, with no due date. Projected to reach 9:30 on Thu, Jun 1, 2034.",
    );
  });

  it("asks to connect OneDrive when the grant is missing", async () => {
    serve({
      ...connected,
      source: { ...connected.source, connected: false, readAt: null },
      sections: [],
    });
    render(<GoalsPanel />);

    const link = await screen.findByRole("link", { name: "Connect OneDrive" });
    expect(link.getAttribute("href")).toBe("/api/fitness/onedrive/connect");
  });

  it("says why a read failed and keeps the last good goals", async () => {
    serve({
      ...connected,
      source: {
        ...connected.source,
        error: "OneDrive did not answer in time.",
      },
    });
    render(<GoalsPanel />);

    expect(
      await screen.findByText(/OneDrive did not answer in time/),
    ).toBeTruthy();
    expect(
      screen.getByRole("region", { name: "Army Fitness Test" }),
    ).toBeTruthy();
  });
});

describe("goal values", () => {
  it("writes each unit the way the sheet does", () => {
    expect(formatGoalValue("s", 735)).toBe("12:15");
    expect(formatGoalValue("s", 9000)).toBe("2:30:00");
    expect(formatGoalValue("s", 40.9)).toBe("0:40.9");
    expect(formatGoalValue("s/mi", 480)).toBe("4:58/km");
    expect(formatGoalValue("lb", 247.5)).toBe("112.3 kg");
    expect(formatGoalValue("%", 10)).toBe("10%");
    expect(formatGoalValue("m", 100)).toBe("100 m");
    expect(formatGoalValue("reps", 62)).toBe("62 reps");
  });

  it("tags a goal taken from the Ideal column", () => {
    expect(
      goalTag(row({ row: 20, label: "Farmer carry", goalColumn: "D" })),
    ).toBe("ideal");
  });
});

describe("columns", () => {
  it("splits the sections in order at about half the rows", () => {
    const named = (name: string, n: number): GoalSection => ({
      name,
      test: null,
      pointsNow: null,
      pointsGoal: null,
      pointsMax: null,
      scoringNote: null,
      rows: Array.from({ length: n }, (_, i) =>
        row({ row: i, label: `${name} ${i}` }),
      ),
    });
    const columns = splitByRows([
      named("Run", 4),
      named("AFT", 5),
      named("FBI", 4),
      named("Body", 2),
      named("Strength", 4),
    ]);
    expect(columns.map((c) => c.map((s) => s.name))).toEqual([
      ["Run", "AFT"],
      ["FBI", "Body", "Strength"],
    ]);
  });

  it("dates the latest result, short beside it and in full on hover", () => {
    const today = new Date(2026, 10, 3);
    expect(daysSince("2026-04-17", today)).toBe(200);
    expect(agoWords(0)).toBe("today");
    expect(agoWords(1)).toBe("1 day ago");
    expect(agoWords(13)).toBe("13 days ago");
    expect(agoWords(35)).toBe("5 weeks ago");
    expect(agoWords(214)).toBe("7 months ago");
    expect(agoWords(800)).toBe("2 years ago");
    expect(
      latestDetail(
        {
          metric: "hand-release-push-ups",
          value: 40,
          basis: "Measured",
          evidence: "AFT of 2026-04-17",
          on: "2026-04-17",
        },
        today,
      ),
    ).toBe("Measured Apr 17, 2026 (200 days ago): AFT of 2026-04-17.");
  });

  it("says in words that a modeled value was worked out, not done", () => {
    expect(
      latestDetail(
        {
          metric: "run-10mi",
          value: 5400,
          basis: "Modeled",
          evidence: "modeled from your VDOT 36.4 anchor of 2026-04-17",
          on: "2026-04-17",
        },
        new Date(2026, 10, 3),
      ),
    ).toBe(
      "Modeled, not done as this event, from data through Apr 17, 2026 (200 days ago): modeled from your VDOT 36.4 anchor of 2026-04-17.",
    );
  });

  it("labels each outside standard by its source and level", () => {
    const pullUps = {
      ...row({ row: 30, label: "Pull-ups", goal: 15 }),
      unit: "reps",
    } as GoalRow;
    const fbi = { source: "FBI", level: "max (10 pts)", value: 20, note: "" };
    expect(standardLabel(pullUps, fbi)).toBe("FBI max 20 reps");
    expect(standardLabel({ ...pullUps, goal: 20 }, fbi)).toBe("FBI max");
  });

  it("tags a goal set at the FBI 10-point mark as FBI max, though its note names Evoke too", () => {
    expect(
      goalTag(
        row({
          row: 12,
          label: "Pull-ups",
          note: "2027 goal 20 is the FBI PFT 10-point mark, the harder standard. Evoke's standard is 15 strict pull-ups (Kuenzle and Johnston).",
        }),
      ),
    ).toBe("FBI max");
  });

  it("drops the sheet's inferred tag from a goal pinned to the 3200 m goal", () => {
    const tenMile = row({
      row: 8,
      label: "10 mile run",
      note: "inferred from the Harbor Ten-Miler, 2:05:10 on 19 Oct 2025",
    });
    expect(goalTag(tenMile)).toBe("inferred");
    expect(
      goalTag({ ...tenMile, goalBasisLabel: "pinned to 3200 m goal" }),
    ).toBeNull();
  });

  it("tags Evoke from its standards, with the set count where the row is a one-rep max", () => {
    const squat = {
      ...row({
        row: 21,
        label: "Back Squat",
        goal: 315,
        note: "beats Evoke's 250 lb x5",
      }),
      unit: "lb",
    } as GoalRow;
    expect(goalTag(squat)).toBeNull();
    expect(
      standardLabel(squat, {
        source: "Evoke",
        level: "SFAS-ready",
        value: 250,
        note: "",
        display: "250 lb ×5",
      }),
    ).toBe("Evoke SFAS-ready 250 lb ×5");

    const aet = {
      ...row({ row: 6, label: "Aerobic threshold pace", goal: 480 }),
      unit: "s/mi",
    } as GoalRow;
    expect(
      standardLabel(aet, {
        source: "Evoke",
        level: "SFAS-ready",
        value: 480,
        note: "",
      }),
    ).toBe("Evoke SFAS-ready");
  });
});

describe("forecastDataLine", () => {
  it("names the data date alone when nothing more is needed", () => {
    expect(
      forecastDataLine({
        probability: 0.5,
        projected: null,
        method: "plan",
        evidence: "",
        hoursToReach: null,
        dataThrough: "2026-10-30",
        needsData: null,
      }),
    ).toBe("Data through Oct 30, 2026.");
  });

  it("says when a forecast has no dated data", () => {
    expect(
      forecastDataLine({
        probability: null,
        projected: null,
        method: "none",
        evidence: "",
        hoursToReach: null,
        needsData:
          "3 dated readings over 42 days to make a trend; the log has 0",
      }),
    ).toBe(
      "No dated data. Needs more data: 3 dated readings over 42 days to make a trend; the log has 0.",
    );
  });
});

describe("where each number comes from", () => {
  it("gives a modeled value's data date, source, and model", () => {
    expect(
      latestDetail(
        {
          metric: "run-2mi",
          value: 990,
          basis: "Modeled",
          evidence: "modeled from your VDOT 36.4 anchor of 2026-04-17",
          on: "2026-04-17",
          source: "the time trial in your profile",
          model:
            "Daniels and Gilbert VDOT race equivalence (1979): the time trial's VDOT gives the equal time at this distance",
        },
        new Date(2026, 10, 3),
      ),
    ).toBe(
      "Modeled, not done as this event, from data through Apr 17, 2026 (200 days ago): modeled from your VDOT 36.4 anchor of 2026-04-17. Source: the time trial in your profile. Model: Daniels and Gilbert VDOT race equivalence (1979): the time trial's VDOT gives the equal time at this distance.",
    );
  });

  it("gives a measured value's source and no model", () => {
    expect(
      latestDetail(
        {
          metric: "hand-release-push-ups",
          value: 40,
          basis: "Measured",
          evidence: "AFT of 2026-04-17",
          on: "2026-04-17",
          source: "an AFT entered on the Data tab",
          model: null,
        },
        new Date(2026, 10, 3),
      ),
    ).toBe(
      "Measured Apr 17, 2026 (200 days ago): AFT of 2026-04-17. Source: an AFT entered on the Data tab.",
    );
  });

  it("gives a forecast's data range, sources, and model", () => {
    const forecast = {
      probability: 0.4,
      projected: 2000,
      method: "trajectory" as const,
      evidence: "",
      hoursToReach: null,
      dataFrom: "2026-05-01",
      dataThrough: "2026-11-05",
      sources:
        "runs from Garmin, and the time trial of 2026-04-17 in your profile",
      model:
        "Banister impulse-response training model (Banister 1975, Busso 2003)",
      needsData: null,
    };
    expect(forecastDataLine(forecast)).toBe(
      "Data: May 1, 2026 to Nov 5, 2026. Sources: runs from Garmin, and the time trial of 2026-04-17 in your profile.",
    );
    expect(forecastModelLine(forecast)).toBe(
      "Model: Banister impulse-response training model (Banister 1975, Busso 2003).",
    );
    expect(
      forecastModelLine({ ...forecast, model: null, method: "held" }),
    ).toBe("No model: the goal is met today and is held, not forecast.");
  });

  it("says what inferred means, with the note's basis", () => {
    const r = row({
      row: 6,
      label: "10 mile run",
      note: "2027 goal inferred from the 5-mile",
    });
    expect(tagDetail("inferred", r)).toBe(
      "Inferred: your sheet had no usable number here, so this goal was worked out from your own records. Basis: 2027 goal inferred from the 5-mile",
    );
    expect(tagDetail("FBI max", r)).toBeNull();
  });

  it("defines measured, modeled, training, inferred, forecast, and the warning mark on the tab", async () => {
    serve(connected);
    render(<GoalsPanel />);
    const terms = await screen.findByTestId("terms");
    expect(TERMS.map((t) => t.term)).toEqual([
      "Measured",
      "Modeled",
      "Training",
      "Inferred",
      "Forecast",
      "Warning mark",
    ]);
    expect(screen.getByTestId("terms-link").getAttribute("href")).toBe(
      "#goal-terms",
    );
    for (const { term } of TERMS)
      expect(within(terms).getByText(term).tagName).toBe("DT");
  });
});
