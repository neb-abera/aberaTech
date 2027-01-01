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
import type { GoalRow, Goals, Summary } from "../../core/api";
import GoalPage, { goalText, parseGoal, workbookPlace } from "../GoalPage";
import GoalsPanel, { gapText } from "../GoalsPanel";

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
    goalEditable: true,
    ...partial,
  };
}

function goals(rows: GoalRow[], canWrite = true): Goals {
  return {
    source: {
      origin: "OneDrive",
      configured: true,
      connected: true,
      readAt: "2026-12-17T09:00:00Z",
      modified: null,
      error: null,
      sheetName: "goals",
      canWrite,
      path: "Documents/physical fitness/physical fitness goals.xlsx",
    },
    dueOn: "2027-12-31",
    weeklyHours: 7,
    weekBasis: "",
    sections: [
      {
        name: "Goals",
        test: null,
        pointsNow: null,
        pointsGoal: null,
        pointsMax: null,
        scoringNote: null,
        rows,
      },
    ],
  };
}

const fiveMile = row({
  row: 4,
  label: "5 mile run",
  metric: "run-5mi",
  unit: "s",
  lowerIsBetter: true,
  goal: 2040,
  goalFormula: "TIME(0,34,0)",
  current: {
    metric: "run-5mi",
    value: 2250,
    basis: "Measured",
    evidence: "River loop 5-mile",
    on: "2026-08-15",
  },
});

/** Serves the goals, then answers each save with the given response. */
function serve(body: Goals, save?: Response) {
  const fetch = vi.spyOn(globalThis, "fetch");
  fetch.mockImplementation((_input, init) => {
    if (init?.method === "PUT" && save) return Promise.resolve(save.clone());
    return Promise.resolve(
      new Response(JSON.stringify(body), {
        headers: { "Content-Type": "application/json" },
      }),
    );
  });
  return fetch;
}

describe("goal text", () => {
  it("types a time as the clock and a count as the number", () => {
    expect(goalText("s", 2040)).toBe("34:00");
    expect(goalText("s", 40.9)).toBe("0:40.9");
    expect(goalText("s/mi", 480)).toBe("4:58");
    expect(goalText("lb", 180)).toBe("81.6");
    expect(goalText("reps", null)).toBe("");
  });

  it("reads a typed goal in the row's unit, or says what is wrong", () => {
    expect(parseGoal("s", "9:30")).toEqual({ value: 570 });
    expect(parseGoal("s", "1:10:54")).toEqual({ value: 4254 });
    expect(parseGoal("%", "10")).toEqual({ value: 10 });
    expect(parseGoal("%", "1")).toEqual({ error: "Enter 3 to 50 %." });
    expect(parseGoal("s", "fast")).toEqual({
      error: "Enter a time, such as 9:30 or 1:10:54.",
    });
  });
});

describe("GoalPage", () => {
  it("opens from the goal's name to the goal, where you are, and the forecast", async () => {
    serve(goals([fiveMile]));
    render(<GoalsPanel />);

    fireEvent.click(await screen.findByRole("button", { name: "5 mile run" }));

    expect(screen.getByRole("region", { name: "Goal" })).toBeTruthy();
    expect(screen.getByRole("region", { name: "Where you are" })).toBeTruthy();
    expect(screen.getByRole("region", { name: "Forecast" })).toBeTruthy();
    // The number leads, with how old it is and how far from the goal.
    const standing = screen.getByRole("region", { name: "Where you are" });
    expect(standing.textContent).toMatch(/37:30Measured/);
    expect(standing.textContent).toMatch(/3:30 to go · goal 34:00/);
    expect(screen.getByTestId("latest-detail").textContent).toMatch(
      /^Measured Aug 15, 2026/,
    );
    const input = screen.getByRole("textbox", {
      name: "5 mile run goal",
    }) as HTMLInputElement;
    expect(input.value).toBe("34:00");
    expect(
      screen.getByText(
        /Saves to cell F4 \(2027 column\) of OneDrive › Documents › physical fitness › physical fitness goals\.xlsx, sheet goals\./,
      ),
    ).toBeTruthy();
  });

  it("shows the new goal at once and saves it to the workbook in seconds", async () => {
    const fetch = serve(goals([fiveMile]), new Response(null, { status: 204 }));
    render(<GoalsPanel />);
    fireEvent.click(await screen.findByRole("button", { name: "5 mile run" }));

    fireEvent.change(screen.getByRole("textbox", { name: "5 mile run goal" }), {
      target: { value: "32:30" },
    });
    fireEvent.click(
      screen.getByRole("button", { name: "Save the 5 mile run goal" }),
    );

    // The row's goal moves before the server answers.
    expect(screen.getAllByText("32:30").length).toBeGreaterThan(0);
    const put = fetch.mock.calls.find(([, init]) => init?.method === "PUT");
    expect(String(put?.[0])).toBe("/api/fitness/goals/workbook/4");
    expect(JSON.parse(String(put?.[1]?.body))).toEqual({ value: 1950 });
    await screen.findByText(
      "Saved to cell F4 of OneDrive › Documents › physical fitness › physical fitness goals.xlsx, sheet goals.",
    );
  });

  it.each([
    // 75 kg is 165.35 lb, and the workbook holds pounds.
    ["Bodyweight", "bodyweight-lb", "lb", 170, "75", 165.35],
    // 4:40 a km is 7:30.6 a mile, and the workbook holds minutes a mile.
    ["AeT pace", "aet-pace", "s/mi", 480, "4:40", 450.6],
  ])(
    "saves a %s goal typed in metric in the workbook's own unit",
    async (label, metric, unit, goal, typed, saved) => {
      const fetch = serve(
        goals([
          row({ row: 9, label, metric, unit, goal, lowerIsBetter: true }),
        ]),
        new Response(null, { status: 204 }),
      );
      render(<GoalsPanel />);
      fireEvent.click(await screen.findByRole("button", { name: label }));
      fireEvent.change(screen.getByRole("textbox", { name: `${label} goal` }), {
        target: { value: typed },
      });
      fireEvent.click(
        screen.getByRole("button", { name: `Save the ${label} goal` }),
      );
      const put = fetch.mock.calls.find(([, init]) => init?.method === "PUT");
      expect(JSON.parse(String(put?.[1]?.body))).toEqual({ value: saved });
      await screen.findByText(/^Saved to cell F9/);
    },
  );

  it("refuses a weight goal the workbook could not hold, in kilograms", async () => {
    const fetch = serve(
      goals([
        row({
          row: 9,
          label: "Bodyweight",
          metric: "bodyweight-lb",
          unit: "lb",
          goal: 170,
        }),
      ]),
    );
    render(<GoalsPanel />);
    fireEvent.click(await screen.findByRole("button", { name: "Bodyweight" }));
    fireEvent.change(screen.getByRole("textbox", { name: "Bodyweight goal" }), {
      target: { value: "900" },
    });
    fireEvent.click(
      screen.getByRole("button", { name: "Save the Bodyweight goal" }),
    );
    expect(screen.getByText(/^Enter .* kg\.$/)).toBeTruthy();
    expect(fetch.mock.calls.some(([, init]) => init?.method === "PUT")).toBe(
      false,
    );
  });

  it("puts the goal back and offers to connect again when the grant only reads", async () => {
    serve(
      goals([fiveMile]),
      new Response(
        JSON.stringify({
          error: "OneDrive refused the save.",
          needsGrant: true,
        }),
        { status: 409, headers: { "Content-Type": "application/json" } },
      ),
    );
    render(<GoalsPanel />);
    fireEvent.click(await screen.findByRole("button", { name: "5 mile run" }));

    fireEvent.change(screen.getByRole("textbox", { name: "5 mile run goal" }), {
      target: { value: "32:30" },
    });
    fireEvent.click(
      screen.getByRole("button", { name: "Save the 5 mile run goal" }),
    );

    await screen.findByText("Not saved. OneDrive refused the save.");
    await waitFor(() =>
      expect(screen.queryByRole("cell", { name: /32:30/ })).toBeNull(),
    );
    expect(
      screen
        .getByRole("link", { name: "Connect OneDrive" })
        .getAttribute("href"),
    ).toBe("/api/fitness/onedrive/connect");
  });

  it("refuses a goal outside the row's range without sending it", async () => {
    const fetch = serve(goals([fiveMile]));
    render(<GoalsPanel />);
    fireEvent.click(await screen.findByRole("button", { name: "5 mile run" }));

    fireEvent.change(screen.getByRole("textbox", { name: "5 mile run goal" }), {
      target: { value: "soon" },
    });
    fireEvent.click(
      screen.getByRole("button", { name: "Save the 5 mile run goal" }),
    );

    expect(
      screen.getByText("Enter a time, such as 9:30 or 1:10:54."),
    ).toBeTruthy();
    expect(fetch.mock.calls.some(([, init]) => init?.method === "PUT")).toBe(
      false,
    );
  });

  it("says where to change a goal the sheet works out", async () => {
    serve(
      goals([
        row({
          row: 19,
          label: "Bench Press",
          metric: "bench-1rm-lb",
          unit: "lb",
          goal: 247.5,
          goalEditable: false,
          goalFormula: "A19*$F$17",
        }),
      ]),
    );
    render(<GoalsPanel />);
    fireEvent.click(await screen.findByRole("button", { name: "Bench Press" }));

    expect(
      screen.getByText(
        /OneDrive › Documents › physical fitness › physical fitness goals\.xlsx, sheet goals works this goal out with =A19\*\$F\$17\. Change it there\./,
      ),
    ).toBeTruthy();
    expect(
      screen.queryByRole("textbox", { name: "Bench Press goal" }),
    ).toBeNull();
  });

  it("offers no save when the server's copy is read-only", async () => {
    const readOnly = goals([row({ row: 4, label: "Pull-ups" })], false);
    readOnly.source = {
      ...readOnly.source,
      origin: "file",
      path: "/fixtures/goals.xlsx",
    };
    serve(readOnly);
    render(<GoalsPanel />);
    fireEvent.click(await screen.findByRole("button", { name: "Pull-ups" }));

    expect(
      screen.getByText(
        /^This copy is read-only\. Change this goal in cell F4 of goals\.xlsx, sheet goals, a copy on the server/,
      ),
    ).toBeTruthy();
    expect(
      screen.queryByRole("button", { name: "Save the Pull-ups goal" }),
    ).toBeNull();
  });

  it("says a goal pinned to the 3200 m goal moves with it", async () => {
    serve(
      goals([
        row({
          row: 12,
          label: "2 mile run",
          metric: "run-2mi",
          unit: "s",
          goal: 574,
          goalBasisLabel: "pinned to 3200 m",
          goalBasis: "The 2-mile equal to 3200 m in 9:30.",
        }),
      ]),
    );
    render(<GoalsPanel />);
    fireEvent.click(await screen.findByRole("button", { name: "2 mile run" }));

    expect(
      screen.getByText(/Set from your 3200 m goal\. .*Change the 3200 m goal/),
    ).toBeTruthy();
  });

  it("offers to connect OneDrive again before a save when the grant only reads", async () => {
    serve(goals([fiveMile], false));
    render(<GoalsPanel />);
    fireEvent.click(await screen.findByRole("button", { name: "5 mile run" }));

    expect(screen.getByRole("link", { name: "Connect OneDrive" })).toBeTruthy();
  });

  it("names the workbook so it reads the same on any device", () => {
    const g = goals([fiveMile]);
    expect(workbookPlace(g)).toBe(
      "OneDrive › Documents › physical fitness › physical fitness goals.xlsx, sheet goals",
    );
    expect(
      workbookPlace({
        ...g,
        source: { ...g.source, origin: "file", path: "/fixtures/goals.xlsx" },
      }),
    ).toBe(
      "goals.xlsx, sheet goals, a copy on the server that runs this page (not your OneDrive file)",
    );
  });

  it("gives the gap at the goal's precision", () => {
    const row = { ...fiveMile, unit: "s", goal: 570, lowerIsBetter: true };
    expect(gapText(row, 920.2)).toBe("5:50 to go");
    expect(gapText({ ...row, goal: 49.5 }, 52.3)).toBe("0:02.8 to go");
    expect(gapText(row, 560)).toBe("goal met");
  });

  // Neb, 2026-12-20: the chips and arrow links that shared one row were
  // "disorganized and ugly". Each kind is now a headed list of full rows.
  it("lists the logs that open here apart from the links to the Calculators tab", () => {
    serve(goals([]));
    const onOpenTab = vi.fn();
    const sprint = row({
      row: 30,
      label: "300m sprint",
      metric: "sprint-300m",
      unit: "s",
    });
    render(
      <GoalPage
        row={sprint}
        test="fbi"
        goals={goals([sprint])}
        summary={{ places: [] } as unknown as Summary}
        onChanged={() => {}}
        onGoalSaved={() => {}}
        onOpenTab={onOpenTab}
        standing={null}
        forecastParts={null}
      />,
    );

    const names = (list: HTMLElement) =>
      within(list)
        .getAllByRole("button")
        .map((b) => b.textContent);
    const logs = screen.getByRole("list", { name: "Log here" });
    expect(names(logs)).toEqual([
      "Log an FBI testOpen ▾",
      "Races and time trialsOpen ▾",
      "Where you trainedOpen ▾",
    ]);
    const tools = screen.getByRole("list", { name: "On the Calculators tab" });
    expect(names(tools)).toEqual([
      "Run time forecastCalculators →",
      "Pace calculatorCalculators →",
      "Training pacesCalculators →",
    ]);

    // A log opens right under its own row, and says how to close it.
    const places = within(logs).getByRole("button", {
      name: "Where you trained",
    });
    expect(places.getAttribute("aria-expanded")).toBe("false");
    fireEvent.click(places);
    expect(places.getAttribute("aria-expanded")).toBe("true");
    expect(places.textContent).toBe("Where you trainedClose ▴");
    expect(places.nextElementSibling?.getAttribute("aria-label")).toBe(
      "Where you trained",
    );

    fireEvent.click(
      within(tools).getByRole("button", { name: "Training paces" }),
    );
    expect(onOpenTab).toHaveBeenCalledWith("calculators", "paces");
  });
});
