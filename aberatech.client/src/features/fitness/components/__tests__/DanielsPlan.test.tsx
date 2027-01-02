// @vitest-environment jsdom
import { readFileSync } from "node:fs";
import {
  cleanup,
  fireEvent,
  render,
  screen,
  within,
} from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  pacesSummary,
  scrambledBands,
} from "../../core/__tests__/paces.fixture";
import {
  easyStep,
  fasterEasy,
  lag,
  twoWeeks,
  unknownStep,
} from "../../core/__tests__/plan.fixture";
import type { Summary } from "../../core/api";
import type { RunPlan } from "../../core/runPlan";
import DanielsPlan from "../DanielsPlan";
import Part from "../Part";

// Invented: the Easy band of the pace fixture.
const summary = {
  trainingPaces: scrambledBands.filter((band) => band.zone === "E"),
  settings: { startVdot: 45 },
  anchor: null,
} as unknown as Summary;

/** Invented bands, out of Daniels' order, with an LT pace or none. */
const fivePaces = pacesSummary(306);

/** The same bands at another saved incline, or with none saved. */
const atIncline = (
  treadmillGradePercent: number | null,
  ltSecondsPerKm: number | null = null,
) =>
  ({
    ...pacesSummary(ltSecondsPerKm),
    settings: { startVdot: 45, treadmillGradePercent, ltSecondsPerKm },
  }) as unknown as Summary;

/** "5:40" as 340 seconds. */
const seconds = (clock: string) => {
  const [min, sec] = clock.split(":").map(Number);
  return min * 60 + sec;
};

const ready: RunPlan = { status: "ready", runs: twoWeeks };

/** The page as it reads at 09:00 on a day. */
function on(
  day: string,
  plan: RunPlan = ready,
  onRetry = () => {},
  fitness: Summary = summary,
) {
  vi.setSystemTime(new Date(`${day}T09:00:00`));
  return render(
    <DanielsPlan plan={plan} summary={fitness} onRetry={onRetry} />,
  );
}

const today = () => screen.getByRole("region", { name: "Today's run" });
const week = () => screen.getByRole("region", { name: "The week" });

beforeEach(() => vi.useFakeTimers({ toFake: ["Date"] }));
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

describe("DanielsPlan", () => {
  it("shows today's run with no taps: time, treadmill speed, pace, then distance", () => {
    on("2026-06-09");

    expect(today().textContent).toContain("Today, Tuesday 9 June");
    const order = [
      "Q2",
      "Repetitions",
      "45 min",
      "9.0 to 8.0 km/h",
      "12.0 km/h",
      "About 7 km",
    ].map((words) => today().textContent?.indexOf(words) ?? -1);
    expect(order.every((at) => at >= 0)).toBe(true);
    expect([...order].sort((a, b) => a - b)).toEqual(order);
  });

  it("lists every step with its time and its treadmill speed", () => {
    on("2026-06-09");

    const steps = within(today()).getByRole("list", { name: "Steps" });
    expect(steps.textContent).toContain(
      "20 min Easy, 9.0 to 8.0 km/h (6:40 to 7:30/km)",
    );
    expect(steps.textContent).toContain("6 times");
    expect(steps.textContent).toContain("60 s Run 200 m, 12.0 km/h");
    expect(steps.textContent).toContain("90 s Jog 200 m, 8.0 km/h");
  });

  it("says every treadmill speed is at 1% incline, and the pace is the road's", () => {
    // Neb, 2026-12-30: "the treadmill km/h should show that pace by default
    // instead of at 0%... I definitely want to keep the regular (road, track
    // etc) pacing".
    on("2026-06-09");
    expect(today().textContent).toContain("Easy, treadmill at 1% incline");
    expect(today().textContent).toContain("6:40 to 7:30/km on road or track");
    expect(today().textContent).toContain("Run 200 m, treadmill at 1% incline");
    expect(today().textContent).not.toContain("incline 1");
    expect(week().textContent).toContain(
      "Treadmill km/h is at 1% incline. Min per km is for road or track.",
    );
  });

  it("names each quality day Q1 to Q3, on today's run and in the week", () => {
    // Neb, 2026-12-30: "Where is the identification of \"Q\" quality training
    // days".
    on("2026-06-09");
    expect(within(today()).getByRole("heading", { level: 3 }).textContent).toBe(
      "Q2 Repetitions",
    );
    expect(week().textContent).toContain("60 min Q1 Long run");
    expect(week().textContent).toContain("45 min Q2 Repetitions");
    expect(week().textContent).toContain("40 min E day");
    expect(week().textContent).toContain("Quality days: Q1 Sun, Q2 Tue.");
  });

  it("gives Daniels' E day rule on a day with no run, and never calls it rest", () => {
    // Neb, 2026-12-30: "you have two rest days but I know for a fact he
    // writes something else in there about what workout to do if you aren't
    // going to rest".
    on("2026-06-10");
    expect(today().textContent).toContain(
      "E day, Wednesday 10 June. No run is needed: the week reaches its time on the other days. To run anyway, take an E run of 30 minutes or more at 9.0 to 8.0 km/h on 1% incline, or 6:40 to 7:30/km on the road.",
    );
    expect(today().textContent).toContain("Next:");
    expect(today().textContent).not.toContain("No run today");
    expect(within(week()).queryByText("Rest")).toBeNull();
    const wednesday = within(week()).getByText(/^Wed 10 Jun/).parentElement;
    expect(wednesday?.textContent).toContain(
      "E dayNo run needed, or 30 min or more at 9.0 to 8.0 km/h",
    );
  });

  it("names the next run on a day with none, and the first before the plan", () => {
    on("2026-06-10");
    expect(today().textContent).toContain("Tomorrow, Thursday 11 June");
    cleanup();

    on("2026-06-01");
    expect(today().textContent).toContain("The plan starts Sunday 7 June.");
    cleanup();

    on("2026-07-01");
    expect(today().textContent).toContain(
      "The plan ended on Thursday 18 June.",
    );
  });

  it("shows the week's seven days and its time, and opens a day on a tap", () => {
    on("2026-06-09");

    expect(week().textContent).toContain("7 Jun to 13 Jun");
    expect(week().textContent).toContain("Week 1 of 2");
    expect(week().textContent).toContain("2 h 25 min on 3 runs, about 22 km");
    expect(within(week()).getAllByText(/^No run needed/)).toHaveLength(4);

    expect(week().textContent).toContain("40 min E day");

    const day = within(week()).getByRole("button", { name: /Tue 9 Jun/ });
    expect(day.textContent).toContain("45 min Q2 Repetitions");
    expect(day.textContent).toContain("12.0 km/h");
    expect(day.getAttribute("aria-expanded")).toBe("false");
    fireEvent.click(day);
    expect(day.getAttribute("aria-expanded")).toBe("true");
  });

  it("says a one-step run once, with nothing to open", () => {
    on("2026-06-07");
    expect(today().textContent?.match(/60 min/g)).toHaveLength(1);
    expect(today().textContent?.match(/9\.0 to 8\.0 km\/h/g)).toHaveLength(1);
    expect(
      within(week()).queryByRole("button", { name: /Sun 7 Jun/ }),
    ).toBeNull();
  });

  it("steps between weeks, stops at the ends, and comes back in one tap", () => {
    on("2026-06-09");
    const before = within(week()).getByRole("button", { name: "Week before" });
    const after = within(week()).getByRole("button", { name: "Week after" });
    expect(before).toHaveProperty("disabled", true);

    fireEvent.click(after);
    expect(week().textContent).toContain("Week 2 of 2");
    expect(after).toHaveProperty("disabled", true);
    // Today's run stays while another week shows.
    expect(today().textContent).toContain("Today, Tuesday 9 June");

    fireEvent.click(
      within(week()).getByRole("button", { name: "Back to 7 Jun to 13 Jun" }),
    );
    expect(week().textContent).toContain("Week 1 of 2");
  });

  it("lists his Daniels paces, Mod, and his LT pace with no taps, each with its treadmill speed", () => {
    // Neb, 2026-12-30: "where did the section go that tells me my paces?
    // Daniels has an easy, marathon, tempo, interval, repetition etc paces."
    // Neb, 2026-12-31: "add the MOD pace that is mentioned to abera.tech on
    // the plan and calculator portions, and add my lactate threshold pace".
    on("2026-06-09", ready, () => {}, fivePaces);
    const paces = screen.getByRole("table", { name: "Your training paces" });
    expect(
      within(paces)
        .getAllByRole("row")
        .slice(1)
        .map((row) => row.textContent),
    ).toEqual([
      "E Easy5:40 to 6:4010.1 to 8.6",
      "Mod Moderate5:50 to 5:569.8 to 9.7",
      "M Marathon5:05 to 5:3011.3 to 10.4",
      "T Threshold4:46 to 5:0012.0 to 11.5",
      "LT Lactate threshold5:0611.3",
      "I Interval4:20 to 4:3013.2 to 12.8",
      "R Repetition4:02 to 4:1014.2 to 13.8",
    ]);
    expect(within(paces).getAllByRole("columnheader")[2].textContent).toBe(
      "Treadmill at 1% incline, km/h",
    );
    const card = screen.getByRole("region", { name: "Your training paces" });
    expect(card.textContent).toContain("200 m in 48 to 50 s");
    expect(card.textContent).toContain("400 m in 1:37 to 1:40");
    expect(card.textContent).toContain(
      "Min per km is the pace on road or track.",
    );
    // Each added row says where its number comes from.
    expect(card.textContent).toContain(
      "Mod is 12 to 19 s per km (20 to 30 s per mile) faster than the middle of your E band.",
    );
    // The logged LT is 6 s per km slower than the slow end of the T band.
    expect(card.textContent).toContain(
      "LT is the lactate threshold pace you logged from your test, on the Data tab. It is 6 s per km slower than your T band.",
    );
  });

  it("reads each band faster end first in both columns of the paces table", () => {
    // Daniels prints a band with its faster pace first (Daniels' Running
    // Formula, 4th edition, Table 5.2, page 80). The speed column ran the
    // other way, so a row's two ranges did not line up end for end.
    on("2026-06-09", ready, () => {}, fivePaces);
    const paces = screen.getByRole("table", { name: "Your training paces" });
    const bands = within(paces)
      .getAllByRole("row")
      .slice(1)
      .map((row) =>
        within(row)
          .getAllByRole("cell")
          .map((cell) => cell.textContent ?? ""),
      )
      .filter(([pace]) => pace.includes(" to "));
    expect(bands).toHaveLength(6);
    for (const [pace, speed] of bands) {
      const [first, second] = pace.split(" to ").map(seconds);
      const [kmhFirst, kmhSecond] = speed.split(" to ").map(Number);
      expect(first).toBeLessThan(second);
      expect(kmhFirst).toBeGreaterThan(kmhSecond);
    }
  });

  it("reads every speed range and pace range on the tab faster end first", () => {
    on("2026-06-09", ready, () => {}, fivePaces);
    fireEvent.click(
      screen.getByRole("button", { name: "Paces on the calendar" }),
    );
    const text = document.body.textContent ?? "";
    const speeds = [...text.matchAll(/(\d{1,2}\.\d) to (\d{1,2}\.\d)/g)];
    const clocks = [...text.matchAll(/(\d{1,2}:\d\d) to (\d{1,2}:\d\d)/g)];
    // Six bands, and the runs of the day, the week, and the calendar's paces.
    expect(speeds.length).toBeGreaterThan(8);
    expect(clocks.length).toBeGreaterThan(8);
    for (const [range, first, second] of speeds) {
      expect(Number(first), range).toBeGreaterThan(Number(second));
    }
    for (const [range, first, second] of clocks) {
      expect(seconds(first), range).toBeLessThan(seconds(second));
    }
  });

  it("leaves the LT row and its note out when no LT pace is logged", () => {
    on("2026-06-09", ready, () => {}, pacesSummary(null));
    const paces = screen.getByRole("table", { name: "Your training paces" });
    expect(
      within(paces)
        .getAllByRole("rowheader")
        .map((cell) => cell.textContent),
    ).toEqual([
      "E Easy",
      "Mod Moderate",
      "M Marathon",
      "T Threshold",
      "I Interval",
      "R Repetition",
    ]);
    const card = screen.getByRole("region", { name: "Your training paces" });
    expect(card.textContent).not.toContain("LT is");
  });

  it("sets the LT row's treadmill speed to his saved incline", () => {
    on("2026-06-09", ready, () => {}, atIncline(0, 306));
    const paces = screen.getByRole("table", { name: "Your training paces" });
    expect(
      within(paces)
        .getAllByRole("row")
        .map((row) => row.textContent),
    ).toContain("LT Lactate threshold5:0611.8");
  });

  it("names his saved incline over the speeds, and 1% with none saved", () => {
    const head = () =>
      within(
        screen.getByRole("table", { name: "Your training paces" }),
      ).getAllByRole("row")[0].textContent;
    for (const [saved, shown] of [
      [null, 1],
      [0, 0],
      [2, 2],
    ] as const) {
      on("2026-06-09", ready, () => {}, atIncline(saved));
      expect(head()).toContain(`Treadmill at ${shown}% incline, km/h`);
      cleanup();
    }
  });

  it("prints the server's speed in each band's row, and converts none itself", () => {
    // 5:40 to 6:40 per km is 10.1 to 8.6 km/h by the client's arithmetic.
    // The server's numbers differ here, and the table prints the server's.
    const bands = scrambledBands.map((band) =>
      band.zone === "E" ? { ...band, kmhLow: 7.1, kmhHigh: 9.9 } : band,
    );
    on("2026-06-09", ready, () => {}, pacesSummary(null, bands));
    const rows = within(
      screen.getByRole("table", { name: "Your training paces" }),
    )
      .getAllByRole("row")
      .map((row) => row.textContent);
    expect(rows[1]).toBe("E Easy5:40 to 6:409.9 to 7.1");
  });

  it("prints one speed for a pace letter in the week and in the pace table", () => {
    // Neb, 2026-12-31: the week listed Easy at one pair of speeds above a
    // table that gave another. Both now print what the server sends: the
    // step's speeds in the week, the band's in the table.
    const bands = scrambledBands.map((band) =>
      band.zone === "E" ? { ...band, kmhLow: 8.0, kmhHigh: 9.0 } : band,
    );
    on("2026-06-11", ready, () => {}, pacesSummary(null, bands));
    const table = within(
      screen.getByRole("table", { name: "Your training paces" }),
    ).getAllByRole("row")[1].textContent;
    expect(table).toContain("9.0 to 8.0");
    expect(today().textContent).toContain("9.0 to 8.0 km/h");
  });

  it("takes the repetition times from the server", () => {
    const bands = scrambledBands.map((band) =>
      band.zone === "R"
        ? {
            ...band,
            repeats: [{ meters: 300, fastSeconds: 61, slowSeconds: 63 }],
          }
        : band,
    );
    on("2026-06-09", ready, () => {}, pacesSummary(null, bands));
    const card = screen.getByRole("region", { name: "Your training paces" });
    expect(card.textContent).toContain("Repetition: 300 m in 61 to 63 s.");
    expect(card.textContent).not.toContain("200 m in");
  });

  it("gives the E day rule at today's Easy speed", () => {
    on("2026-06-10", { ...ready, behind: lag({ now: fasterEasy }) });
    expect(today().textContent).toContain(
      "take an E run of 30 minutes or more at 9.7 to 8.4 km/h on 1% incline, or 5:55 to 6:50/km on the road.",
    );
  });

  it("marks a step whose name it does not know", () => {
    const run = {
      ...twoWeeks[1],
      sets: [{ times: 1, steps: [easyStep(20), unknownStep] }],
    };
    on("2026-06-09", { status: "ready", runs: [run], behind: lag() });
    const steps = within(today()).getByRole("list", { name: "Steps" });
    const [easy, unknown] = within(steps)
      .getAllByText(/km\/h/)
      .map((line) => line.closest("p")?.textContent);
    expect(unknown).toContain(
      "Not a step this page knows. These are the calendar's numbers.",
    );
    expect(easy).not.toContain("Not a step this page knows");
  });

  it("leaves the paces out when the summary has none", () => {
    on("2026-06-09", ready, () => {}, {
      ...summary,
      trainingPaces: [],
    } as unknown as Summary);
    expect(screen.queryByRole("region", { name: "Your training paces" })).toBe(
      null,
    );
  });

  it("drops its own heading inside a section box, which carries the title", () => {
    vi.setSystemTime(new Date("2026-06-09T09:00:00"));
    render(
      <MemoryRouter>
        <Part
          id="training-daniels"
          title="Daniels plan"
          open
          onToggle={() => {}}
        >
          <DanielsPlan plan={ready} summary={summary} onRetry={() => {}} />
        </Part>
      </MemoryRouter>,
    );
    expect(
      screen.getAllByRole("heading", { name: "Daniels plan" }),
    ).toHaveLength(1);
    expect(screen.getByRole("button", { name: "Daniels plan" }).id).toBe(
      "part-training-daniels-header",
    );
    cleanup();

    on("2026-06-09");
    expect(
      screen.getAllByRole("heading", { name: "Daniels plan" }),
    ).toHaveLength(1);
  });

  it("keeps the climb, the paces, and the rules closed until asked", () => {
    on("2026-06-09");
    for (const name of [
      "How the mileage climbs",
      "Paces on the calendar",
      "Rules, sources, and arithmetic",
    ]) {
      const part = screen.getByRole("button", { name });
      expect(part.getAttribute("aria-expanded")).toBe("false");
      fireEvent.click(part);
    }
    const climb = screen.getByRole("table", { name: "How the mileage climbs" });
    expect(within(climb).getAllByRole("row")[2].textContent).toBe(
      "214 Jun 20263 h 20 min30",
    );
    const paces = screen.getByRole("table", { name: "Paces from today on" });
    expect(paces.textContent).toContain("Run 200 m12.04:55 to 5:05");
    expect(paces.textContent).toContain("Easy9.0 to 8.06:40 to 7:30");
    expect(within(paces).getAllByRole("columnheader")[1].textContent).toBe(
      "Treadmill at 1% incline, km/h",
    );
    const rules = screen.getByRole("button", {
      name: "Rules, sources, and arithmetic",
    }).parentElement?.parentElement;
    // The worked example divides out to the speed it states.
    const [, seconds, kmh] =
      rules?.textContent?.match(/3,600 ÷ (\d+) ÷ 1\.045 = ([\d.]+) km\/h/) ??
      [];
    expect((3600 / Number(seconds) / 1.045).toFixed(1)).toBe(kmh);
    // An hour at a speed covers that many kilometers, to the same decimal
    // the run's own estimate prints.
    const [, perHour, inAnHour] =
      rules?.textContent?.match(
        /For Easy that is ([\d.]+) km\/h on the road, so 60 minutes is about ([\d.]+) km/,
      ) ?? [];
    expect(Number(inAnHour)).toBe(Number(perHour));
    for (const words of [
      "5:40 per km is 340 seconds: 3,600 ÷ 340 ÷ 1.045 = 10.1 km/h",
      "each step's time at the speed halfway between the two ends of its pace. For Easy that is 9.8 km/h on the road, so 60 minutes is about 9.8 km.",
      "A repetition runs at one belt speed, the slow end of R. Its name gives the time at that speed.",
      "The calendar turns each into minutes at your E pace.",
      "Q1, Q2, and Q3",
      "an E run of at least 30 minutes",
      "may be no running",
      "Each level holds at least 4 weeks (V.O2 video). The calendar holds these levels for fewer: week 1 and week 2.",
    ])
      expect(rules?.textContent).toContain(words);
  });

  const lagWords = () => {
    const part = screen.getByRole("button", { name: "Paces on the calendar" });
    fireEvent.click(part);
    return part.parentElement?.parentElement?.textContent ?? "";
  };

  it("says the calendar matches when the server counts no run behind", () => {
    on("2026-06-09", { ...ready, behind: lag() });
    expect(lagWords()).toContain(
      "The calendar's paces match your VDOT today, 45.",
    );
  });

  it("says how many runs the calendar is behind, with both Easy speeds", () => {
    on("2026-06-09", {
      ...ready,
      behind: lag({
        runs: 4,
        was: easyStep(0, "Long, easy, incline 1"),
        gives: fasterEasy,
        now: fasterEasy,
      }),
    });
    expect(lagWords()).toContain(
      "The calendar still has Easy at 9.0 to 8.0 km/h on 4 runs from today on. Your VDOT today, 45, gives Easy at 9.7 to 8.4 km/h. This page shows the new numbers. Your watch shows the calendar's.",
    );
    cleanup();

    on("2026-06-09", {
      ...ready,
      behind: lag({
        runs: 1,
        was: easyStep(0, "Easy"),
        gives: fasterEasy,
        now: fasterEasy,
      }),
    });
    expect(lagWords()).toContain("on 1 run from today on.");
  });

  it("names a repetition when its time alone is behind", () => {
    const repetition = (seconds: number) => ({
      ...easyStep(0, `Run 400 in ${seconds} s, incline 1`),
      meters: 400,
      kmhLow: 12,
      kmhHigh: 12,
      zone: "R",
    });
    on("2026-06-09", {
      ...ready,
      behind: lag({ runs: 3, was: repetition(121), gives: repetition(120) }),
    });
    expect(lagWords()).toContain(
      "The calendar still has Run 400 in 121 s at 12.0 km/h on 3 runs from today on. Your VDOT today, 45, gives Run 400 in 120 s at 12.0 km/h. This page shows the new numbers. Your watch shows the calendar's.",
    );
  });

  it("says the site writes the calendar, only where it does", () => {
    on("2026-06-09", { ...ready, behind: lag() });
    expect(lagWords()).not.toContain("writes");
    cleanup();

    on("2026-06-09", { ...ready, behind: lag(), writes: true });
    expect(lagWords()).toContain(
      "The calendar's paces match your VDOT today, 45. This site writes them there when your VDOT or your incline changes.",
    );
    cleanup();

    on("2026-06-09", {
      ...ready,
      behind: lag({ runs: 4, was: easyStep(0), gives: fasterEasy }),
      writes: true,
    });
    expect(lagWords()).toContain(
      "Your watch shows the calendar's. This site starts writing the new numbers to the calendar within 10 minutes of a change.",
    );
  });

  it("says when the last write to the calendar failed", () => {
    const failed = "intervals.icu did not answer; will try again.";
    on("2026-06-09", {
      ...ready,
      behind: lag({ runs: 4, was: easyStep(0), gives: fasterEasy }),
      writes: true,
      writeFailed: failed,
    });
    expect(lagWords()).toContain(
      `Your watch shows the calendar's. The last write to the calendar did not finish: ${failed}`,
    );
    expect(lagWords()).not.toContain("within 10 minutes");
    cleanup();

    // A copy that does not write has no write to report.
    on("2026-06-09", { ...ready, behind: lag(), writeFailed: failed });
    expect(lagWords()).not.toContain("did not finish");
  });

  it("counts the steps it does not know, and says nothing with none", () => {
    on("2026-06-09", { ...ready, behind: lag({ unknownSteps: 2 }) });
    expect(lagWords()).toContain(
      "2 steps from today on have a name this page does not know, and keep the calendar's numbers.",
    );
    cleanup();

    on("2026-06-09", { ...ready, behind: lag() });
    expect(lagWords()).not.toContain("does not know");
  });

  it("lists the paces of the runs from today on, and a past run's are left out", () => {
    // Runs before today print the calendar's text. Their speeds would sit in
    // the table beside today's as a second Easy.
    const past = {
      ...twoWeeks[0],
      sets: [
        { times: 1, steps: [{ ...easyStep(60), kmhLow: 7, kmhHigh: 7.5 }] },
      ],
    };
    on("2026-06-09", {
      status: "ready",
      runs: [past, ...twoWeeks.slice(1)],
      behind: lag(),
    });
    fireEvent.click(
      screen.getByRole("button", { name: "Paces on the calendar" }),
    );
    const paces = screen.getByRole("table", { name: "Paces from today on" });
    expect(paces.textContent).toContain("Easy9.0 to 8.0");
    expect(paces.textContent).not.toContain("7.5 to 7.0");
  });

  it("leaves the rules' examples out when no E pace is on file", () => {
    on("2026-06-09", ready, () => {}, { ...summary, trainingPaces: [] });
    fireEvent.click(
      screen.getByRole("button", { name: "Rules, sources, and arithmetic" }),
    );
    const rules = screen.getByRole("button", {
      name: "Rules, sources, and arithmetic",
    }).parentElement?.parentElement;
    expect(rules?.textContent).toContain("then by 1.045. Each 1% of incline");
    expect(rules?.textContent).not.toMatch(/For Easy that is|per km is/);
  });

  it("holds no worked pace of one athlete in its source", () => {
    // Until 2026-12-31 the rules quoted the owner's E pace, so the public
    // bundle served it.
    const source = readFileSync(
      `${process.cwd()}/src/features/fitness/components/DanielsPlan.tsx`,
      "utf8",
    );
    expect(source).not.toMatch(/\d:\d\d per km is/);
    expect(source).not.toMatch(/÷\s+\d{3} ÷/);
    expect(source).not.toMatch(/of L is \d/);
  });

  it("says what is wrong when there is no plan, and tries again", () => {
    const retry = vi.fn();
    on("2026-06-09", { status: "failed" }, retry);
    screen.getByText("intervals.icu did not send the plan.");
    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
    expect(retry).toHaveBeenCalledOnce();
    cleanup();

    on("2026-06-09", { status: "unconfigured" });
    screen.getByText(/needs an intervals.icu key/);
    cleanup();

    on("2026-06-09", { status: "loading" });
    screen.getByRole("status");
    cleanup();

    on("2026-06-09", { status: "ready", runs: [] });
    screen.getByText(/No planned runs/);
  });
});
