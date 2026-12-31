// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  within,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { twoWeeks } from "../../core/__tests__/plan.fixture";
import type { Summary } from "../../core/api";
import type { RunPlan } from "../../core/runPlan";
import DanielsPlan from "../DanielsPlan";

const summary = {
  trainingPaces: [{ zone: "E", fastSecPerKm: 366, slowSecPerKm: 436 }],
  settings: { startVdot: 40 },
  anchor: null,
} as unknown as Summary;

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
      "Repetitions",
      "45 min",
      "8.0 to 9.0 km/h",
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
      "20 min Easy, 8.0 to 9.0 km/h (6:40 to 7:30/km)",
    );
    expect(steps.textContent).toContain("6 times");
    expect(steps.textContent).toContain("60 s Run 200 m, 12.0 km/h");
    expect(steps.textContent).toContain("90 s Jog 200 m, 8.0 km/h");
  });

  it("names the next run on a rest day, and the first before the plan", () => {
    on("2026-06-10");
    expect(today().textContent).toContain(
      "No run today, Wednesday 10 June. Next:",
    );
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
    expect(within(week()).getAllByText("Rest")).toHaveLength(4);

    expect(week().textContent).toContain("40 min Easy");

    const day = within(week()).getByRole("button", { name: /Tue 9 Jun/ });
    expect(day.textContent).toContain("45 min Repetitions");
    expect(day.textContent).toContain("12.0 km/h");
    expect(day.getAttribute("aria-expanded")).toBe("false");
    fireEvent.click(day);
    expect(day.getAttribute("aria-expanded")).toBe("true");
  });

  it("says a one-step run once, with nothing to open", () => {
    on("2026-06-07");
    expect(today().textContent?.match(/60 min/g)).toHaveLength(1);
    expect(today().textContent?.match(/8\.0 to 9\.0 km\/h/g)).toHaveLength(1);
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

  it("keeps the climb, the paces, and the rules closed until asked", () => {
    on("2026-06-09");
    for (const name of [
      "How the mileage climbs",
      "Your paces per km",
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
    const paces = screen.getByRole("table", { name: "Your paces per km" });
    expect(paces.textContent).toContain("Run 200 m12.04:55 to 5:05");
    screen.getByText(/VDOT today, 40, gives Easy 6:06\/km to 7:16\/km/);
  });

  it("says when the calendar's paces match his fitness today, to 2 s", () => {
    for (const [fastSecPerKm, slowSecPerKm, matches] of [
      [401, 452, true],
      [403, 450, false],
      [400, 453, false],
    ] as const) {
      on("2026-06-09", ready, () => {}, {
        ...summary,
        trainingPaces: [{ zone: "E", fastSecPerKm, slowSecPerKm }],
      } as unknown as Summary);
      fireEvent.click(
        screen.getByRole("button", { name: "Your paces per km" }),
      );
      expect(
        screen.queryByText(
          /The calendar's paces match your VDOT today, 40\./,
        ) !== null,
      ).toBe(matches);
      cleanup();
    }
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
