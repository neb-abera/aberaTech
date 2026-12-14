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
  gap,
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
function stubCalculator(options: { refuse?: string } = {}) {
  const asked: URL[] = [];
  vi.spyOn(globalThis, "fetch").mockImplementation(async (input) => {
    const url = new URL(String(input), "https://abera.test");
    asked.push(url);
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
  return asked;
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
    expect(asked[0].pathname).toBe("/api/fitness/calculator/equivalents");
    expect(asked[0].searchParams.get("vdot")).toBe("41");
    expect(asked[1].searchParams.get("repMeters")).toBe("400");
    expect(asked[1].searchParams.get("reps")).toBe("8");
    expect(asked[1].searchParams.has("weeklyMeters")).toBe(false);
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
    expect(Number(asked[0].searchParams.get("distanceMeters"))).toBeCloseTo(
      42195,
      3,
    );
    expect(asked[0].searchParams.get("seconds")).toBe("10200");
    expect(asked[0].searchParams.has("vdot")).toBe(false);
    // The reps use the VDOT the race gave.
    expect(asked[1].searchParams.get("vdot")).toBe("57.26");
    expect(asked[1].searchParams.get("repMeters")).toBe("800");
    expect(screen.getByRole("columnheader", { name: "Riegel" })).toBeTruthy();
    expect(Number(asked[1].searchParams.get("weeklyMeters"))).toBeCloseTo(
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
    expect(asked.length).toBe(0);
  });
});

describe("gap", () => {
  it("says how much faster or slower the what-if is than now", () => {
    expect(gap(1200, 1260)).toBe("1:00 faster (4.8%)");
    expect(gap(1300, 1260)).toBe("0:40 slower (3.2%)");
    expect(gap(1260, 1260)).toBe("same");
  });
});
