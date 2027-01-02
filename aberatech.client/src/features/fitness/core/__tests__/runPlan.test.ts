import { afterEach, describe, expect, it, vi } from "vitest";
import {
  averageWeek,
  dayName,
  duration,
  fetchRunPlan,
  localToday,
  paceLabel,
  planIncline,
  planLevels,
  plannedThisWeek,
  planPaces,
  planWeeks,
  qualityOf,
  type RunPlan,
  speedLabel,
  stepIncline,
  stepLabel,
  treadmillSpeeds,
  weekFor,
  weekStart,
} from "../runPlan";
import { easyRun, easyStep, lag, repsRun, twoWeeks } from "./plan.fixture";

afterEach(() => vi.unstubAllGlobals());

const ready = (runs = twoWeeks): RunPlan => ({ status: "ready", runs });

describe("weeks", () => {
  it("run Sunday to Saturday, with their minutes and kilometers", () => {
    expect(weekStart("2026-06-13")).toBe("2026-06-07");
    expect(weekStart("2026-06-14")).toBe("2026-06-14");
    expect(
      planWeeks(twoWeeks).map((w) => [w.start, w.end, w.minutes, w.kilometers]),
    ).toEqual([
      ["2026-06-07", "2026-06-13", 145, 22],
      ["2026-06-14", "2026-06-20", 200, 30],
    ]);
  });

  it("keep a week with no run in the count", () => {
    const weeks = planWeeks([
      easyRun("2026-06-07", 30, 4),
      easyRun("2026-06-21", 30, 4),
    ]);
    expect(weeks.map((w) => w.runs.length)).toEqual([1, 0, 1]);
    expect(planWeeks([])).toEqual([]);
  });

  it("show the first before the plan, its own inside, the last after", () => {
    const weeks = planWeeks(twoWeeks);
    expect(weekFor(weeks, "2026-05-01")?.number).toBe(1);
    expect(weekFor(weeks, "2026-06-20")?.number).toBe(2);
    expect(weekFor(weeks, "2026-12-01")?.number).toBe(2);
  });

  it("give planned minutes only inside the plan", () => {
    expect(plannedThisWeek(ready(), "2026-06-13")).toBe(145);
    expect(plannedThisWeek(ready(), "2026-06-06")).toBeNull();
    expect(plannedThisWeek(ready(), "2026-06-21")).toBeNull();
    expect(plannedThisWeek({ status: "failed" }, "2026-06-13")).toBeNull();
  });

  it("group into levels, and average for the forecast", () => {
    const weeks = planWeeks([
      easyRun("2026-06-07", 60, 20),
      easyRun("2026-06-14", 70, 21.5),
      easyRun("2026-06-21", 90, 30),
    ]);
    expect(
      planLevels(weeks).map((l) => [l.first.number, l.last.number, l.minutes]),
    ).toEqual([
      [1, 2, 65],
      [3, 3, 90],
    ]);
    // 345 min over 2 weeks. Each repetition day holds 6 x 200 m at 12 km/h, 0.1 h.
    expect(averageWeek(twoWeeks)).toEqual({
      weeks: 2,
      hours: 2.88,
      intervalHours: 0.1,
    });
    expect(averageWeek([])).toBeNull();
  });
});

describe("labels", () => {
  it("put time first, and say meters where a repetition ends", () => {
    const [run, jog] = repsRun("2026-06-09").sets[1].steps;
    expect(stepLabel(run)).toEqual({ amount: "60 s", name: "Run 200 m" });
    expect(stepLabel(jog)).toEqual({ amount: "90 s", name: "Jog 200 m" });
    expect(stepLabel(easyStep(65))).toEqual({
      amount: "65 min",
      name: "Easy",
    });
    expect(stepLabel({ ...run, text: "Steady", meters: 2000 })).toEqual({
      amount: "2000 m",
      name: "Steady",
    });
    expect(duration(120)).toBe("2 h");
    expect(dayName("2026-06-09")).toBe("Tuesday 9 June");
  });

  it("give the treadmill speed and the pace, and neither for a stride by feel", () => {
    expect(speedLabel(easyStep(20))).toBe("9.0 to 8.0 km/h");
    expect(paceLabel(easyStep(20))).toBe("6:40 to 7:30/km");
    const byFeel = { ...easyStep(1), kmhLow: null, paceFast: null };
    expect(speedLabel(byFeel)).toBeNull();
    expect(paceLabel(byFeel)).toBeNull();
  });

  it("list each speed of a run once, without the recovery jog", () => {
    expect(treadmillSpeeds(repsRun("2026-06-09")).map(speedLabel)).toEqual([
      "9.0 to 8.0 km/h",
      "12.0 km/h",
    ]);
    expect(planPaces(twoWeeks).map((p) => speedLabel(p.step))).toEqual([
      "9.0 to 8.0 km/h",
      "12.0 km/h",
    ]);
  });

  it("name every distance run at one pace", () => {
    const run = repsRun("2026-06-09");
    expect(planPaces([run]).map((p) => p.name)).toEqual(["Easy", "Run 200 m"]);
    const [rep, jog] = run.sets[1].steps;
    const longer = { ...rep, text: "Run 600 in 180 s, incline 1", meters: 600 };
    const mixed = { ...run, sets: [{ times: 1, steps: [longer, jog, rep] }] };
    expect(planPaces([mixed]).map((p) => p.name)).toEqual(["Run 200 to 600 m"]);
  });
});

describe("the treadmill incline", () => {
  // Neb, 2026-12-30: "I do the majority of my training on the treadmill at
  // 1% incline so the treadmill km/h should show that pace by default".
  it("is read from each step, and leaves the step's name", () => {
    const [run, jog] = repsRun("2026-06-09").sets[1].steps;
    expect(stepIncline(easyStep(20))).toBe(1);
    expect(stepIncline(run)).toBe(1);
    expect(stepIncline(easyStep(20, "Easy, incline 1.5"))).toBe(1.5);
    expect(stepIncline(easyStep(20, "Easy"))).toBeNull();
    expect(stepLabel(easyStep(20)).name).toBe("Easy");
    expect(stepLabel(jog)).toEqual({ amount: "90 s", name: "Jog 200 m" });
  });

  it("is one number for the plan, and none when its steps disagree", () => {
    expect(planIncline(twoWeeks)).toBe(1);
    expect(planIncline([easyRun("2026-06-07", 30, 4)])).toBe(1);
    const flat = {
      ...easyRun("2026-06-08", 30, 4),
      sets: [{ times: 1, steps: [easyStep(30, "Easy")] }],
    };
    expect(planIncline([flat])).toBeNull();
    expect(planIncline([...twoWeeks, flat])).toBeNull();
    expect(planIncline([])).toBeNull();
  });
});

describe("quality days", () => {
  // Neb, 2026-12-30: "Where is the identification of \"Q\" quality training
  // days".
  it("carry Daniels' label, and an E day carries none", () => {
    expect(qualityOf(twoWeeks[0])).toEqual({ label: "Q1", name: "Long run" });
    expect(qualityOf(repsRun("2026-06-09"))).toEqual({
      label: "Q2",
      name: "Repetitions",
    });
    expect(qualityOf(easyRun("2026-06-11", 40, 6))).toEqual({
      label: null,
      name: "E day",
    });
  });
});

describe("fetchRunPlan", () => {
  const answer = (body: unknown, status = 200) =>
    vi.stubGlobal(
      "fetch",
      vi.fn().mockResolvedValue(Response.json(body, { status })),
    );

  it("asks for the plan as of the reader's day", async () => {
    // The server prints a run on that day or after it from the VDOT on file.
    answer({ configured: true, runs: [] });
    await fetchRunPlan("2026-06-09");
    expect(vi.mocked(fetch).mock.calls[0][0]).toBe(
      "/api/fitness/plan?today=2026-06-09",
    );
    await fetchRunPlan();
    expect(vi.mocked(fetch).mock.calls[1][0]).toBe(
      `/api/fitness/plan?today=${localToday()}`,
    );
  });

  it("carries what the server says of the calendar's own numbers", async () => {
    const behind = lag({ runs: 3, was: easyStep(0, "Easy") });
    answer({ configured: true, runs: twoWeeks, behind });
    expect(await fetchRunPlan()).toEqual({
      ...ready(),
      behind,
      vdot: null,
      gradePercent: null,
      writes: false,
      writeFailed: null,
    });
    answer({ configured: true, runs: [], vdot: 45, gradePercent: 2 });
    expect(await fetchRunPlan()).toMatchObject({ vdot: 45, gradePercent: 2 });

    const writeFailed = "intervals.icu did not answer; will try again.";
    answer({ configured: true, runs: [], writes: true, writeFailed });
    expect(await fetchRunPlan()).toMatchObject({ writes: true, writeFailed });
  });

  it("tells a plan, no key, and a failure apart", async () => {
    answer({ configured: true, runs: twoWeeks });
    expect(await fetchRunPlan()).toMatchObject(ready());
    answer({ configured: false, runs: [] });
    expect(await fetchRunPlan()).toEqual({ status: "unconfigured" });
    answer({}, 502);
    expect(await fetchRunPlan()).toEqual({ status: "failed" });
    vi.stubGlobal("fetch", vi.fn().mockRejectedValue(new TypeError("offline")));
    expect(await fetchRunPlan()).toEqual({ status: "failed" });
  });
});
