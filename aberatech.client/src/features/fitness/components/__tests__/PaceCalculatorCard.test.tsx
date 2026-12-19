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
import type { Summary } from "../../core/api";
import type {
  Equivalents,
  IntervalOption,
  IntervalTargets,
} from "../../core/calculator";
import PaceCalculatorCard, {
  evenSplits,
  formatSplit,
  gap,
  goalRaces,
  parseRepDistance,
} from "../PaceCalculatorCard";

const daniels = {
  id: "daniels-vdot",
  claim: "A race time implies a VDOT.",
  who: "Jack Daniels",
  work: "Daniels' Running Formula",
  year: 1979,
  url: "https://example.test/daniels",
};
const riegel = {
  id: "riegel",
  claim: "T2 = T1 × (D2 ÷ D1)^1.06.",
  who: "Peter Riegel",
  work: "Athletic Records and Human Endurance",
  year: 1981,
  url: null,
};

function equivalents(riegelSeconds: number | null): Equivalents {
  return {
    vdot: 57.26,
    races: [
      {
        label: "400 m",
        meters: 400,
        danielsSeconds: 70,
        riegelSeconds: riegelSeconds === null ? null : 73,
        extrapolated: true,
      },
      {
        label: "Half marathon",
        meters: 21097.5,
        danielsSeconds: 4882,
        riegelSeconds,
        extrapolated: false,
      },
    ],
    steps: [
      {
        label: "VDOT",
        expression: "47.04 ÷ 0.8216",
        value: "57.3",
        citationId: "daniels-vdot",
      },
    ],
    sources: [daniels, riegel],
  };
}

const interval: IntervalOption = {
  zone: "I",
  name: "Interval",
  fits: true,
  whyNot: null,
  fastRepSeconds: 165,
  slowRepSeconds: 172,
  restLowSeconds: 110,
  restHighSeconds: 172,
  rest: "Jog 1:50 to 2:52. Daniels: active recovery equal to the work bout or slightly less.",
  sessionMeters: 6400,
  capMeters: 5149.9,
  capBasis: "8% of 64.4 km a week",
  withinCap: false,
  maxReps: 6,
};
const repetition: IntervalOption = {
  zone: "R",
  name: "Repetition",
  fits: false,
  whyNot:
    "Each rep would take up to 2:39. Daniels keeps Repetition work bouts to 2 minutes.",
  fastRepSeconds: 153,
  slowRepSeconds: 159,
  restLowSeconds: null,
  restHighSeconds: null,
  rest: "Rest until you feel fully recovered. Daniels gives no time for it.",
  sessionMeters: 6400,
  capMeters: 3218.7,
  capBasis: "5% of 64.4 km a week",
  withinCap: false,
  maxReps: 4,
};
const targets: IntervalTargets = {
  vdot: 57.26,
  options: [interval, repetition],
  steps: [
    {
      label: "Interval rep",
      expression: "800 m × 3:26 to 3:35 per km",
      value: "2:45 to 2:52",
      citationId: null,
    },
  ],
  sources: [daniels],
};

function summaryWith(startVdot: number): Summary {
  return {
    settings: { startVdot, vdotMeasuredOn: "2026-11-01" },
  } as unknown as Summary;
}

/** Answers both calculator routes and records each address asked for. */
function goalRow(metric: string, goal: number, extra = {}) {
  return { metric, unit: "s", goal, ...extra };
}

const goalRows = [
  goalRow("run-2mi", 574),
  goalRow("run-3200m", 570, { lifetime: true }),
  goalRow("run-5mi", 1600),
  goalRow("ruck-12mi", 7200),
  { metric: "pull-ups", unit: "reps", goal: 20 },
];

function stubCalculator(options: { refuse?: string; goals?: unknown[] } = {}) {
  const asked: URL[] = [];
  const signals: (AbortSignal | undefined)[] = [];
  vi.spyOn(globalThis, "fetch").mockImplementation(async (input, init) => {
    const url = new URL(String(input), "https://abera.test");
    asked.push(url);
    if (url.pathname.includes("/calculator/"))
      signals.push(init?.signal ?? undefined);
    if (url.pathname === "/api/fitness/goals") {
      return new Response(
        JSON.stringify({ sections: [{ rows: options.goals ?? [] }] }),
        { status: 200, headers: { "Content-Type": "application/json" } },
      );
    }
    if (options.refuse) {
      return new Response(options.refuse, { status: 400 });
    }
    const body = url.pathname.endsWith("/equivalents")
      ? equivalents(url.searchParams.has("vdot") ? null : 4892)
      : targets;
    return new Response(JSON.stringify(body), {
      status: 200,
      headers: { "Content-Type": "application/json" },
    });
  });
  return Object.assign(asked, { signals });
}

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

describe("parseRepDistance", () => {
  it("reads a bare number as meters and a unit as written", () => {
    expect(parseRepDistance("400")).toBe(400);
    expect(parseRepDistance("800 m")).toBe(800);
    expect(parseRepDistance("1 km")).toBe(1000);
    expect(parseRepDistance("0.5 mi")).toBeCloseTo(804.672, 3);
    expect(parseRepDistance("fast")).toBeNull();
    expect(parseRepDistance("0")).toBeNull();
  });
});

describe("PaceCalculatorCard", () => {
  it("opens on the VDOT on file and 8 × 400 m", async () => {
    const asked = stubCalculator();
    render(<PaceCalculatorCard summary={summaryWith(41)} />);

    await screen.findByText(/VDOT 57.3/);
    const calc = asked.filter((u) => u.pathname.includes("/calculator/"));
    expect(calc[0].pathname).toBe("/api/fitness/calculator/equivalents");
    expect(calc[0].searchParams.get("vdot")).toBe("41");
    expect(calc[1].searchParams.get("repMeters")).toBe("400");
    expect(calc[1].searchParams.get("reps")).toBe("8");
    expect(calc[1].searchParams.has("weeklyMeters")).toBe(false);
    expect(
      screen.getByText(/your current fitness: the profile's starting VDOT/),
    ).toBeTruthy();
    // No race was entered, so Riegel has nothing to scale.
    expect(screen.queryByRole("columnheader", { name: "Riegel" })).toBeNull();
    expect(
      screen.getByText(/its column shows once you enter one/),
    ).toBeTruthy();
  });

  it("sets a what-if race beside current fitness, and resets to it", async () => {
    const asked = stubCalculator();
    render(<PaceCalculatorCard summary={summaryWith(41)} />);
    await screen.findByText(/VDOT 57.3/);
    expect(screen.queryByRole("columnheader", { name: "You now" })).toBeNull();
    asked.length = 0;

    fireEvent.click(screen.getByRole("button", { name: "Marathon" }));
    fireEvent.change(screen.getByLabelText("Race time"), {
      target: { value: "2:50:00" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Calculate" }));

    await screen.findByRole("columnheader", { name: "You now" });
    expect(screen.getByRole("columnheader", { name: "What-if" })).toBeTruthy();
    expect(screen.getByRole("columnheader", { name: "Gap" })).toBeTruthy();
    expect(screen.getByLabelText("What-if against now").textContent).toMatch(
      /You now: VDOT 57.3/,
    );
    // The what-if race, then current fitness at VDOT 41 for the same reps.
    expect(asked.map((u) => u.searchParams.get("vdot"))).toContain("41");

    fireEvent.click(
      screen.getByRole("button", { name: "Reset to my fitness" }),
    );
    await waitFor(() =>
      expect(
        screen.queryByRole("columnheader", { name: "You now" }),
      ).toBeNull(),
    );
    expect((screen.getByLabelText("Race time") as HTMLInputElement).value).toBe(
      "",
    );
    expect((screen.getByLabelText("Reps") as HTMLInputElement).value).toBe("8");
  });

  it("sends a typed race, reps, and weekly distance in base units", async () => {
    const asked = stubCalculator();
    render(<PaceCalculatorCard summary={summaryWith(41)} />);
    await screen.findByText(/VDOT 57.3/);
    asked.length = 0;

    fireEvent.click(screen.getByRole("button", { name: "Marathon" }));
    fireEvent.change(screen.getByLabelText("Race time"), {
      target: { value: "2:50:00" },
    });
    fireEvent.change(screen.getByLabelText("Rep distance"), {
      target: { value: "800" },
    });
    fireEvent.change(screen.getByLabelText("Reps"), { target: { value: "8" } });
    fireEvent.change(screen.getByLabelText("Weekly distance"), {
      target: { value: "40 mi" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Calculate" }));

    await screen.findByText(/from 42\.195 km in 2:50:00/);
    const race = asked.find(
      (u) => u.pathname.endsWith("/equivalents") && !u.searchParams.has("vdot"),
    ) as URL;
    const reps = asked.find(
      (u) =>
        u.pathname.endsWith("/intervals") &&
        u.searchParams.get("vdot") === "57.26",
    ) as URL;
    expect(Number(race.searchParams.get("distanceMeters"))).toBeCloseTo(
      42195,
      3,
    );
    expect(race.searchParams.get("seconds")).toBe("10200");
    expect(race.searchParams.has("vdot")).toBe(false);
    // The reps use the VDOT the race gave.
    expect(reps.searchParams.get("vdot")).toBe("57.26");
    expect(reps.searchParams.get("repMeters")).toBe("800");
    expect(screen.getByRole("columnheader", { name: "Riegel" })).toBeTruthy();
    expect(Number(reps.searchParams.get("weeklyMeters"))).toBeCloseTo(
      64373.76,
      2,
    );
  });

  it("shows each output with its rest, limit, arithmetic, and sources", async () => {
    stubCalculator();
    render(<PaceCalculatorCard summary={summaryWith(41)} />);
    await screen.findByText(/VDOT 57.3/);

    const table = screen.getByRole("table", { name: "Race equivalents" });
    const half = within(table).getByText("Half marathon").closest("tr");
    expect(half?.textContent).toContain("1:21:22");
    expect(half?.textContent).toContain("3:51"); // per km
    expect(half?.textContent).toContain("6:12"); // per mile
    expect(within(table).getByText(/400 m †/)).toBeTruthy();
    expect(
      screen.getByText(/Under 1,500 m neither model applies/),
    ).toBeTruthy();

    const block = screen.getByRole("group", { name: "Interval pace (I)" });
    expect(block.textContent).toContain("2:45 to 2:52");
    expect(block.textContent).toContain("Jog 1:50 to 2:52");
    // Each pace says what it trains, so the choice between them is on the page.
    expect(block.textContent).toContain("Trains aerobic power (VO2max)");
    expect(screen.getByText(/Trains speed and running economy/)).toBeTruthy();
    expect(block.textContent).toContain("6.40 km of a 5.15 km limit");
    expect(block.textContent).toContain("8% of 64.4 km a week");
    expect(block.textContent).toContain("Cut it to 6 reps");
    expect(
      screen.getByText(/Repetition pace \(R\): does not fit/),
    ).toBeTruthy();
    expect(
      screen.getByText(/Daniels keeps Repetition work bouts to 2 minutes/),
    ).toBeTruthy();

    expect(screen.getByText("Arithmetic behind the equivalents")).toBeTruthy();
    expect(screen.getByText("47.04 ÷ 0.8216")).toBeTruthy();
    expect(screen.getByText("Arithmetic behind the reps")).toBeTruthy();
    expect(screen.getByText("Assumptions")).toBeTruthy();
    const link = screen.getByRole("link", {
      name: "Daniels' Running Formula (1979)",
    });
    expect(link.getAttribute("href")).toBe("https://example.test/daniels");
    // A source with no address is still named, once.
    expect(
      screen.getAllByText(/Athletic Records and Human Endurance \(1981\)/)
        .length,
    ).toBe(1);
  });

  it("gives even splits for a typed race, and none for the VDOT on file", async () => {
    stubCalculator();
    render(<PaceCalculatorCard summary={summaryWith(41)} />);
    await screen.findByText(/VDOT 57.3/);
    expect(screen.queryByRole("table", { name: "Even splits" })).toBeNull();

    fireEvent.change(screen.getByLabelText("Race distance"), {
      target: { value: "3200 m" },
    });
    fireEvent.change(screen.getByLabelText("Race time"), {
      target: { value: "12:00" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Calculate" }));

    const table = await screen.findByRole("table", { name: "Even splits" });
    expect(screen.getByText(/Even splits for 3200 m in 12:00/)).toBeTruthy();
    const row = (label: string) =>
      within(table).getByText(label).closest("tr")?.textContent;
    expect(row("400 m")).toBe("400 m1:30.08");
    expect(row("800 m")).toBe("800 m3:00.04");
    expect(row("200 m")).toBe("200 m45.0 s16");
    expect(row("1 mi")).toBe("1 mi6:02.11.99");
    expect(within(table).queryByText("5 km")).toBeNull();
    expect(screen.getByText(/3:45\/km/)).toBeTruthy();

    fireEvent.click(
      screen.getByRole("button", { name: "Reset to my fitness" }),
    );
    await waitFor(() =>
      expect(screen.queryByRole("table", { name: "Even splits" })).toBeNull(),
    );
  });

  it("sets his lifetime goal as the race, beside current fitness", async () => {
    stubCalculator({ goals: goalRows });
    render(<PaceCalculatorCard summary={summaryWith(41)} />);
    await screen.findByText(/VDOT 57.3/);

    fireEvent.click(
      await screen.findByRole("button", {
        name: "Set to my goal: 3200 m in 9:30",
      }),
    );
    await screen.findByRole("columnheader", { name: "You now" });
    expect((screen.getByLabelText("Race time") as HTMLInputElement).value).toBe(
      "9:30",
    );
    const table = screen.getByRole("table", { name: "Even splits" });
    expect(within(table).getByText("400 m").closest("tr")?.textContent).toBe(
      "400 m1:11.38",
    );
    expect(screen.getByRole("button", { name: "2 mi in 9:34" })).toBeTruthy();
    expect(screen.getByRole("button", { name: "5 mi in 26:40" })).toBeTruthy();
  });

  it("takes a tap while a calculation runs, and shows the newest one", async () => {
    const asked = stubCalculator({ goals: goalRows });
    render(<PaceCalculatorCard summary={summaryWith(41)} />);
    await screen.findByText(/VDOT 57.3/);

    const goal = await screen.findByRole("button", {
      name: "Set to my goal: 3200 m in 9:30",
    });
    fireEvent.click(goal);
    // Still live while the first calculation is in flight.
    const fiveMile = screen.getByRole("button", { name: "5 mi in 26:40" });
    expect(fiveMile.getAttribute("aria-disabled")).not.toBe("true");
    expect((goal as HTMLButtonElement).disabled).toBe(false);
    const goalSignals = asked.signals.slice(-2);
    expect(goalSignals.map((s) => s?.aborted)).toEqual([false, false]);
    fireEvent.click(fiveMile);
    // The goal's requests are cancelled the moment the next tap lands.
    expect(goalSignals.map((s) => s?.aborted)).toEqual([true, true]);

    await screen.findByText(/Even splits for 5 mi in 26:40/);
    await waitFor(() =>
      expect(screen.queryByLabelText("Calculating")).toBeNull(),
    );
    expect(screen.queryByText(/Even splits for 3200 m/)).toBeNull();
    expect((screen.getByLabelText("Race time") as HTMLInputElement).value).toBe(
      "26:40",
    );
  });

  it("pins Distance, opaque only while the table is scrolled", async () => {
    stubCalculator();
    render(<PaceCalculatorCard summary={summaryWith(41)} />);
    const table = await screen.findByRole("table", {
      name: "Race equivalents",
    });
    const head = within(table).getByRole("columnheader", { name: "Distance" });
    expect(getComputedStyle(head).position).toBe("sticky");
    expect(getComputedStyle(head).backgroundColor).toBe("rgba(0, 0, 0, 0)");

    const box = table.parentElement as HTMLElement;
    box.scrollLeft = 120;
    fireEvent.scroll(box);
    await waitFor(() =>
      expect(getComputedStyle(head).backgroundColor).not.toBe(
        "rgba(0, 0, 0, 0)",
      ),
    );
  });

  it("names the field that cannot be read and asks the server nothing", async () => {
    const asked = stubCalculator();
    render(<PaceCalculatorCard summary={summaryWith(41)} />);
    await screen.findByText(/VDOT 57.3/);
    asked.length = 0;

    fireEvent.change(screen.getByLabelText("Race distance"), {
      target: { value: "5 km" },
    });
    fireEvent.change(screen.getByLabelText("Race time"), {
      target: { value: "fast" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Calculate" }));

    expect(await screen.findByText(/Race time: for example/)).toBeTruthy();
    expect(asked.length).toBe(0);

    fireEvent.change(screen.getByLabelText("Race time"), {
      target: { value: "17:45" },
    });
    fireEvent.change(screen.getByLabelText("Reps"), {
      target: { value: "2.5" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Calculate" }));
    expect(await screen.findByText(/Reps: a whole number/)).toBeTruthy();
    expect(asked.length).toBe(0);
  });

  it("shows the server's own sentence when it refuses the numbers", async () => {
    stubCalculator({ refuse: "Rep distance 100 m to 5 km." });
    render(<PaceCalculatorCard summary={summaryWith(41)} />);

    expect(await screen.findByText("Rep distance 100 m to 5 km.")).toBeTruthy();
  });

  it("waits for a race when no usable VDOT is on file", async () => {
    const asked = stubCalculator();
    render(<PaceCalculatorCard summary={summaryWith(0)} />);

    fireEvent.click(screen.getByRole("button", { name: "Calculate" }));

    await waitFor(() =>
      expect(
        screen.getByText("Enter a race distance and its time."),
      ).toBeTruthy(),
    );
    expect(
      asked.filter((u) => u.pathname.includes("/calculator/")).length,
    ).toBe(0);
  });
});

describe("evenSplits", () => {
  it("scales the race time by distance and keeps splits inside the race", () => {
    const splits = evenSplits(3200, 720);
    expect(splits.map((s) => s.label)).toEqual([
      "100 m",
      "200 m",
      "400 m",
      "800 m",
      "1 km",
      "1200 m",
      "1 mi",
      "2 km",
    ]);
    expect(splits.find((s) => s.label === "400 m")?.seconds).toBe(90);
    expect(splits.find((s) => s.label === "1 km")?.seconds).toBe(225);
    expect(evenSplits(5000, 1200).slice(-1)[0]?.label).toBe("5 km");
  });

  it("keeps tenths, as a track watch does", () => {
    expect(formatSplit(15)).toBe("15.0 s");
    expect(formatSplit(71.25)).toBe("1:11.3");
    expect(formatSplit(142.5)).toBe("2:22.5");
    expect(formatSplit(605.3)).toBe("10:05");
  });
});

describe("goalRaces", () => {
  it("keeps timed runs at a set distance, the lifetime goal first", () => {
    const races = goalRaces(goalRows as never);
    expect(races.map((r) => r.label)).toEqual([
      "3200 m in 9:30",
      "2 mi in 9:34",
      "5 mi in 26:40",
    ]);
    expect(races[0].lifetime).toBe(true);
  });
});

describe("gap", () => {
  it("says how much faster or slower the what-if is than now", () => {
    expect(gap(1200, 1260)).toBe("1:00 faster (4.8%)");
    expect(gap(1300, 1260)).toBe("0:40 slower (3.2%)");
    expect(gap(1260, 1260)).toBe("same");
  });
});
