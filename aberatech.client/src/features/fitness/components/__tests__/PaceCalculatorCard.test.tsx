// @vitest-environment jsdom

import { readFileSync } from "node:fs";
import {
  act,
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
import {
  buildPaceTable,
  PACE_COLUMNS,
  PACE_DISTANCES,
} from "../../core/paceTable";
import PaceCalculatorCard, {
  goalRaces,
  parseRepDistance,
} from "../PaceCalculatorCard";
import { formatSplit, gap } from "../PaceTable";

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

const races = goalRaces(goalRows as never);

/** Answers both calculator routes and records each address asked for. */
function stubCalculator(
  options: { refuse?: string; hold?: () => Promise<unknown> } = {},
) {
  const asked: URL[] = [];
  const signals: (AbortSignal | undefined)[] = [];
  vi.spyOn(globalThis, "fetch").mockImplementation(async (input, init) => {
    const url = new URL(String(input), "https://abera.test");
    asked.push(url);
    if (url.pathname.includes("/calculator/"))
      signals.push(init?.signal ?? undefined);
    await options.hold?.();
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

/** The text of one cell of the pace table, by row label and heading. */
/** The columns drawn before the reader asks for paces per mile. */
const SHOWN: string[] = PACE_COLUMNS.filter((c) => c !== "Per mile");

function cell(label: string, column: (typeof PACE_COLUMNS)[number]): string {
  const table = screen.getByRole("table", { name: "Paces" });
  const rows = within(table).getAllByRole("row") as HTMLTableRowElement[];
  const row = rows.find(
    (r) => r.cells[0]?.textContent?.replace(" †", "") === label,
  );
  if (!row) throw new Error(`no row ${label}`);
  return row.cells[SHOWN.indexOf(column)]?.textContent ?? "";
}

/** The pace table's headings, and how many tables the card draws. */
function shape(): { tables: number; headings: string[] } {
  const tables = screen.getAllByRole("table");
  return {
    tables: tables.length,
    headings: within(tables[0])
      .getAllByRole("columnheader")
      .map((h) => h.textContent ?? ""),
  };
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
    render(<PaceCalculatorCard summary={summaryWith(41)} goals={[]} />);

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
    // No race was entered: the columns stay, and their cells say so.
    expect(shape().headings).toEqual([...SHOWN]);
    expect(cell("Half marathon", "Race, Daniels")).toBe("1:21:22");
    expect(cell("Half marathon", "Split in race")).toBe("-");
    expect(cell("Half marathon", "Race now")).toBe("-");
    expect(cell("Half marathon", "Gap")).toBe("-");
    expect(cell("Half marathon", "Race, Riegel")).toBe("-");
    // Every heading says what it means, one tap away.
    for (const column of SHOWN) {
      fireEvent.click(
        screen.getByRole("button", { name: `What ${column} means` }),
      );
      const tip = await screen.findByRole("tooltip");
      expect(tip.textContent?.length).toBeGreaterThan(20);
      if (column === "Split in race") {
        expect(tip.textContent).toContain("Enter a race or a goal to fill it.");
      }
      fireEvent.click(document.body);
      await waitFor(() => expect(screen.queryByRole("tooltip")).toBeNull());
    }
  });

  it("sets a what-if race beside current fitness, and resets to it", async () => {
    const asked = stubCalculator();
    render(<PaceCalculatorCard summary={summaryWith(41)} goals={[]} />);
    await screen.findByText(/VDOT 57.3/);
    expect(cell("Half marathon", "Race now")).toBe("-");
    asked.length = 0;

    fireEvent.click(screen.getByRole("button", { name: "Marathon" }));
    fireEvent.change(screen.getByLabelText("Race time"), {
      target: { value: "2:50:00" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Calculate" }));

    await waitFor(() =>
      expect(cell("Half marathon", "Race now")).toBe("1:21:22"),
    );
    expect(cell("Half marathon", "Gap")).toBe("same");
    expect(cell("Half marathon", "Race, Riegel")).toBe("1:21:32");
    expect(screen.getByLabelText("What-if against now").textContent).toMatch(
      /You now: VDOT 57.3/,
    );
    // The what-if race, then current fitness at VDOT 41 for the same reps.
    expect(asked.map((u) => u.searchParams.get("vdot"))).toContain("41");

    fireEvent.click(
      screen.getByRole("button", { name: "Reset to my fitness" }),
    );
    await waitFor(() => expect(cell("Half marathon", "Race now")).toBe("-"));
    expect((screen.getByLabelText("Race time") as HTMLInputElement).value).toBe(
      "",
    );
    expect((screen.getByLabelText("Reps") as HTMLInputElement).value).toBe("8");
  });

  it("sends a typed race, reps, and weekly distance in base units", async () => {
    const asked = stubCalculator();
    render(<PaceCalculatorCard summary={summaryWith(41)} goals={[]} />);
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

    await screen.findByText("42.195 km in 2:50:00", { selector: "strong" });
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
    await waitFor(() =>
      expect(cell("Half marathon", "Race, Riegel")).toBe("1:21:32"),
    );
    expect(Number(reps.searchParams.get("weeklyMeters"))).toBeCloseTo(
      64373.76,
      2,
    );
  });

  it("shows each output with its rest, limit, arithmetic, and sources", async () => {
    stubCalculator();
    render(<PaceCalculatorCard summary={summaryWith(41)} goals={[]} />);
    await screen.findByText(/VDOT 57.3/);

    const table = screen.getByRole("table", { name: "Paces" });
    const half = within(table).getByText("Half marathon").closest("tr");
    expect(half?.textContent).toContain("1:21:22");
    expect(half?.textContent).toContain("3:51"); // per km
    expect(half?.textContent).not.toContain("6:12"); // per mile, off
    fireEvent.click(
      screen.getByRole("checkbox", { name: "Show pace per mile too" }),
    );
    expect(half?.textContent).toContain("6:12");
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
    render(<PaceCalculatorCard summary={summaryWith(41)} goals={[]} />);
    await screen.findByText(/VDOT 57.3/);
    expect(cell("400 m", "Split in race")).toBe("-");

    fireEvent.change(screen.getByLabelText("Race distance"), {
      target: { value: "3200 m" },
    });
    fireEvent.change(screen.getByLabelText("Race time"), {
      target: { value: "12:00" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Calculate" }));

    // The splits show on the tap. The server's cells read as calculating.
    expect(cell("400 m", "Split in race")).toBe("1:30.0");
    expect(cell("400 m", "Race, Daniels")).toBe("…");
    await waitFor(() => expect(cell("400 m", "Race, Daniels")).toBe("1:10"));
    expect(
      screen.getByText("3200 m in 12:00", { selector: "strong" }),
    ).toBeTruthy();
    expect(cell("200 m", "Split in race")).toBe("45.0 s");
    expect(cell("1 mile", "Split in race")).toBe("6:02.1");
    // Longer than the race: no piece of it.
    expect(cell("5 km", "Split in race")).toBe("-");
    expect(screen.getByText(/3:45\/km/)).toBeTruthy();

    fireEvent.click(
      screen.getByRole("button", { name: "Reset to my fitness" }),
    );
    await waitFor(() => expect(cell("400 m", "Split in race")).toBe("-"));
  });

  // Neb, 2026-12-20: no matter what gets typed in, the same columns. On
  // aberaTech #598 an empty race drew one table of 4 columns and a goal drew
  // a 3-column table above a 7-column one.
  it("draws one table with the same columns for every input", async () => {
    stubCalculator();
    render(<PaceCalculatorCard summary={summaryWith(41)} goals={races} />);
    await screen.findByText(/VDOT 57.3/);
    const expected = { tables: 1, headings: [...SHOWN] };
    const rowsNow = () =>
      (
        within(screen.getByRole("table", { name: "Paces" })).getAllByRole(
          "row",
        ) as HTMLTableRowElement[]
      )
        .slice(1)
        .map((r) => r.cells[0]?.textContent?.replace(" †", ""));
    const allRows = PACE_DISTANCES.map((d) => d.label);
    expect(shape()).toEqual(expected);
    expect(rowsNow()).toEqual(allRows);

    // A typed race.
    fireEvent.change(screen.getByLabelText("Race distance"), {
      target: { value: "5 km" },
    });
    fireEvent.change(screen.getByLabelText("Race time"), {
      target: { value: "17:45" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Calculate" }));
    expect(shape()).toEqual(expected);
    await waitFor(() => expect(cell("5 km", "Race, Riegel")).not.toBe("…"));
    expect(shape()).toEqual(expected);
    expect(rowsNow()).toEqual(allRows);

    // Set to my goal.
    fireEvent.click(
      await screen.findByRole("button", {
        name: "Set to my goal: 3200 m in 9:30",
      }),
    );
    expect(shape()).toEqual(expected);
    await screen.findByText("3200 m in 9:30", { selector: "strong" });
    await waitFor(() =>
      expect(screen.queryByLabelText("Calculating")).toBeNull(),
    );
    expect(shape()).toEqual(expected);

    // A goal chip.
    fireEvent.click(screen.getByRole("button", { name: "5 mi in 26:40" }));
    await screen.findByText("5 mi in 26:40", { selector: "strong" });
    await waitFor(() =>
      expect(screen.queryByLabelText("Calculating")).toBeNull(),
    );
    expect(shape()).toEqual(expected);

    // Back to the VDOT on file.
    fireEvent.click(
      screen.getByRole("button", { name: "Reset to my fitness" }),
    );
    await waitFor(() => expect(cell("400 m", "Split in race")).toBe("-"));
    expect(shape()).toEqual(expected);
    expect(rowsNow()).toEqual(allRows);
  });

  it("builds its one table in one place", () => {
    // A second table, or a second row type, is how the two shapes came
    // about. The card draws PaceTable, and PaceTable draws the only <Table>.
    const read = (name: string) =>
      readFileSync(
        `${process.cwd()}/src/features/fitness/components/${name}`,
        "utf8",
      );
    const card = read("PaceCalculatorCard.tsx");
    const table = read("PaceTable.tsx");
    expect(card.match(/<Table[\s>]/g)).toBeNull();
    expect(card.match(/<PaceTable[\s>]/g)?.length).toBe(1);
    expect(table.match(/<Table[\s>]/g)?.length).toBe(1);
    expect(table.match(/<TableHead>/g)?.length).toBe(1);
  });

  it("sets his lifetime goal as the race, beside current fitness", async () => {
    stubCalculator();
    render(<PaceCalculatorCard summary={summaryWith(41)} goals={races} />);
    await screen.findByText(/VDOT 57.3/);

    fireEvent.click(
      await screen.findByRole("button", {
        name: "Set to my goal: 3200 m in 9:30",
      }),
    );
    await waitFor(() => expect(cell("400 m", "Race now")).not.toBe("…"));
    expect((screen.getByLabelText("Race time") as HTMLInputElement).value).toBe(
      "9:30",
    );
    expect(cell("400 m", "Split in race")).toBe("1:11.3");
    expect(screen.getByRole("button", { name: "2 mi in 9:34" })).toBeTruthy();
    expect(screen.getByRole("button", { name: "5 mi in 26:40" })).toBeTruthy();
  });

  it("takes a tap while a calculation runs, and shows the newest one", async () => {
    const asked = stubCalculator();
    render(<PaceCalculatorCard summary={summaryWith(41)} goals={races} />);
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
    // The goal's requests are canceled the moment the next tap lands.
    expect(goalSignals.map((s) => s?.aborted)).toEqual([true, true]);

    await screen.findByText("5 mi in 26:40", { selector: "strong" });
    await waitFor(() =>
      expect(screen.queryByLabelText("Calculating")).toBeNull(),
    );
    expect(
      screen.queryByText("3200 m in 9:30", { selector: "strong" }),
    ).toBeNull();
    expect((screen.getByLabelText("Race time") as HTMLInputElement).value).toBe(
      "26:40",
    );
  });

  // The goals took 1.1 s live, and their buttons pushed the open card down.
  it("shows nothing until the goals and the first answer are in", async () => {
    let answer = () => {};
    const held = new Promise<void>((resolve) => {
      answer = resolve;
    });
    stubCalculator({ hold: () => held });
    const summary = summaryWith(41);
    const { rerender } = render(
      <PaceCalculatorCard summary={summary} goals={null} />,
    );
    const waiting = () => {
      expect(screen.getByLabelText("Loading the pace calculator")).toBeTruthy();
      expect(screen.queryByRole("table")).toBeNull();
      expect(screen.queryByRole("button")).toBeNull();
    };
    waiting();
    rerender(<PaceCalculatorCard summary={summary} goals={races} />);
    waiting();
    answer();
    await screen.findByRole("table", { name: "Paces" });
    expect(cell("5 km", "Race, Daniels")).not.toBe("…");
    expect(
      screen.getByRole("button", { name: /^Set to my goal/ }),
    ).toBeTruthy();
  });

  it("opens after 10 s when an answer does not come", async () => {
    vi.useFakeTimers();
    try {
      stubCalculator({ hold: () => new Promise(() => {}) });
      render(<PaceCalculatorCard summary={summaryWith(41)} goals={null} />);
      expect(screen.queryByLabelText("Race time")).toBeNull();
      await act(() => vi.advanceTimersByTimeAsync(10_000));
      expect(screen.getByLabelText("Race time")).toBeTruthy();
    } finally {
      vi.useRealTimers();
    }
  });

  // Each tap took these away and the answer brought them back, so the page
  // below moved about 1,200 px twice on a phone.
  it("keeps every section in place while a tap calculates", async () => {
    let held: Promise<void> | undefined;
    let answer = () => {};
    stubCalculator({ hold: () => held ?? Promise.resolve() });
    render(<PaceCalculatorCard summary={summaryWith(41)} goals={races} />);
    await screen.findByText(/VDOT 57.3/);
    const outline = () =>
      [
        "Arithmetic behind the equivalents",
        "Targets for 8 × 400 m",
        "Assumptions",
        "Sources",
      ].map((title) => screen.queryAllByText(title).length);
    const settled = outline();
    expect(settled).toEqual([1, 1, 1, 1]);

    for (const [tap, compares] of [
      [/^Set to my goal/, true],
      ["Reset to my fitness", false],
    ] as const) {
      held = new Promise<void>((resolve) => {
        answer = resolve;
      });
      fireEvent.click(screen.getByRole("button", { name: tap }));
      const parts = () => ({
        outline: outline(),
        whatIf: screen.queryAllByLabelText("What-if against now").length,
        youNow: screen.queryAllByText(/^You now: /).length,
      });
      const calculating = parts();
      expect(screen.getByLabelText("Calculating")).toBeTruthy();
      expect(cell("5 km", "Race, Daniels")).toBe("…");
      expect(calculating).toEqual({
        outline: settled,
        whatIf: compares ? 1 : 0,
        youNow: compares ? 1 : 0,
      });
      answer();
      await waitFor(() =>
        expect(screen.queryByLabelText("Calculating")).toBeNull(),
      );
      expect(cell("5 km", "Race, Daniels")).not.toBe("…");
      expect(parts()).toEqual(calculating);
    }
  });

  it("pins Distance, opaque only while the table is scrolled", async () => {
    stubCalculator();
    render(<PaceCalculatorCard summary={summaryWith(41)} goals={[]} />);
    const table = await screen.findByRole("table", { name: "Paces" });
    const head = within(table).getAllByRole("columnheader")[0];
    expect(getComputedStyle(head).position).toBe("sticky");
    // On an iPhone a heading or a distance never breaks over two lines.
    expect(getComputedStyle(head).whiteSpace).toBe("nowrap");
    expect(
      getComputedStyle(within(table).getByText("Half marathon")).whiteSpace,
    ).toBe("nowrap");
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
    render(<PaceCalculatorCard summary={summaryWith(41)} goals={[]} />);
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

  it("calculates a race with both rep fields empty, and no interval rows", async () => {
    const asked = stubCalculator();
    render(<PaceCalculatorCard summary={summaryWith(41)} goals={[]} />);
    await screen.findByText(/VDOT 57.3/);
    asked.length = 0;

    fireEvent.change(screen.getByLabelText("Race distance"), {
      target: { value: "3 mi" },
    });
    fireEvent.change(screen.getByLabelText("Race time"), {
      target: { value: "18:00" },
    });
    fireEvent.change(screen.getByLabelText("Rep distance"), {
      target: { value: "" },
    });
    fireEvent.change(screen.getByLabelText("Reps"), { target: { value: "" } });
    fireEvent.click(screen.getByRole("button", { name: "Calculate" }));

    await screen.findByText("3 mi in 18:00", { selector: "strong" });
    await waitFor(() =>
      expect(cell("Half marathon", "Race, Riegel")).not.toBe("…"),
    );
    expect(screen.queryByText(/^(Rep distance|Reps):/)).toBeNull();
    expect(cell("1 mile", "Split in race")).toBe("6:00.0");
    expect(asked.some((u) => u.pathname.endsWith("/equivalents"))).toBe(true);
    expect(asked.some((u) => u.pathname.endsWith("/intervals"))).toBe(false);
    expect(screen.queryByText(/^Targets for/)).toBeNull();
  });

  it("names the rep field that is missing when only one is filled", async () => {
    const asked = stubCalculator();
    render(<PaceCalculatorCard summary={summaryWith(41)} goals={[]} />);
    await screen.findByText(/VDOT 57.3/);
    asked.length = 0;

    fireEvent.change(screen.getByLabelText("Reps"), { target: { value: "" } });
    fireEvent.click(screen.getByRole("button", { name: "Calculate" }));
    expect(
      await screen.findByText(
        "Reps: enter how many, or clear Rep distance too.",
      ),
    ).toBeTruthy();

    fireEvent.change(screen.getByLabelText("Reps"), { target: { value: "6" } });
    fireEvent.change(screen.getByLabelText("Rep distance"), {
      target: { value: "" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Calculate" }));
    expect(
      await screen.findByText(
        "Rep distance: enter one, such as 400 m, or clear Reps too.",
      ),
    ).toBeTruthy();
    expect(asked.length).toBe(0);
  });

  it("shows the server's own sentence when it refuses the numbers", async () => {
    stubCalculator({ refuse: "Rep distance 100 m to 5 km." });
    render(<PaceCalculatorCard summary={summaryWith(41)} goals={[]} />);

    expect(await screen.findByText("Rep distance 100 m to 5 km.")).toBeTruthy();
  });

  it("waits for a race when no usable VDOT is on file", async () => {
    const asked = stubCalculator();
    render(<PaceCalculatorCard summary={summaryWith(0)} goals={[]} />);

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

describe("buildPaceTable", () => {
  it("gives every row every column, whatever the input", () => {
    const none = buildPaceTable({ race: null, equivalents: null, now: null });
    const race = { label: "3200 m in 12:00", meters: 3200, seconds: 720 };
    const typed = buildPaceTable({ race, equivalents: null, now: null });
    expect(none.map((r) => r.label)).toEqual(typed.map((r) => r.label));
    for (const row of [...none, ...typed]) {
      expect(Object.keys(row).sort()).toEqual([
        "evenSplit",
        "extrapolated",
        "label",
        "meters",
        "now",
        "perKm",
        "perMile",
        "riegel",
        "whole",
      ]);
    }
  });

  it("scales the race time by distance and keeps splits inside the race", () => {
    const race = { label: "3200 m in 12:00", meters: 3200, seconds: 720 };
    const rows = buildPaceTable({ race, equivalents: null, now: null });
    const split = (label: string) =>
      rows.find((r) => r.label === label)?.evenSplit;
    expect(split("400 m")).toBe(90);
    expect(split("1 km")).toBe(225);
    expect(split("2 km")).toBe(450);
    expect(split("2 mile")).toBeNull();
    // The server has not answered: its cells wait, the splits do not.
    expect(rows.find((r) => r.label === "400 m")?.whole).toBeUndefined();
  });

  it("marks a cell the input gives no value as null", () => {
    const rows = buildPaceTable({
      race: null,
      equivalents: equivalents(null),
      now: null,
    });
    const half = rows.find((r) => r.label === "Half marathon");
    expect(half?.whole).toBe(4882);
    expect(half?.perKm).toBeCloseTo(4882 / 21.0975, 6);
    expect(half?.evenSplit).toBeNull();
    expect(half?.now).toBeNull();
    expect(half?.riegel).toBeNull();
    // The server sent no 100 m row.
    expect(rows.find((r) => r.label === "100 m")?.whole).toBeNull();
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
