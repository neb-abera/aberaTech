// @vitest-environment jsdom
/**
 * The gate, from the user's chair: an unconfigured deployment explains itself,
 * a stranger gets a sign-in button and no data, and the owner gets the
 * console. The whole point of the feature being fail-closed is testable only
 * from out here.
 */

import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { BrowserRouter, MemoryRouter, useLocation } from "react-router";
import { afterEach, describe, expect, it, vi } from "vitest";
import {
  easyStep,
  fasterEasy,
  lag,
  twoWeeks,
} from "../../core/__tests__/plan.fixture";
import FitnessPanel from "../FitnessPanel";

/** The panel reads the open tab from the URL, so it needs a router. */
/** The signed-in owner with an empty summary. */
function mockOwner() {
  vi.stubGlobal(
    "fetch",
    vi.fn().mockImplementation((url: RequestInfo | URL) => {
      const path = String(url);
      if (path.includes("/api/fitness/me")) {
        return Promise.resolve(
          json({
            configured: true,
            signedIn: true,
            hevyApi: false,
            intervalsIcu: false,
          }),
        );
      }
      if (path.includes("/api/fitness/summary")) {
        return Promise.resolve(json(emptySummary));
      }
      return Promise.reject(new Error(`unexpected ${path}`));
    }),
  );
}

/** The address the router holds, so a test can read it back. */
function Address() {
  const { pathname, search, hash } = useLocation();
  return <output data-testid="address">{pathname + search + hash}</output>;
}

const address = () => screen.getByTestId("address").textContent ?? "";

function mount(entry = "/fitness") {
  return render(
    <MemoryRouter initialEntries={[entry]}>
      <FitnessPanel />
      <Address />
    </MemoryRouter>,
  );
}

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

function json(body: unknown): Response {
  return new Response(JSON.stringify(body), {
    headers: { "Content-Type": "application/json" },
  });
}

const emptySummary = {
  digest: {
    date: "2026-09-07",
    bottomLine: "Fix first: weight loss. On track: aerobic base.",
    text: "abera.tech/fitness: Monday 2026-09-07",
    lines: [],
  },
  settings: {
    referenceHr: 152,
    ltSecondsPerKm: 340,
    planMinutesPerWeek: 160,
    startVdot: 41,
    vdotMeasuredOn: null,
    currentWeightKg: 80,
    birthYear: 1993,
    pastPeakDistanceMeters: 3218.688,
    pastPeakSeconds: 790,
    pastPeakYear: 2017,
    homeAltitudeMeters: 1200,
    pastPeakWeightKg: 82.5,
    goalWeightKg: 71.7,
    maxWeightAdjustmentFraction: 0.1,
    female: null,
    availableHoursPerWeek: 7,
    sustainedWeeklyHours: null,
    ltHr: null,
  },
  aerobicTrend: [
    { month: "2026-07", medianSecPerKm: 447, runs: 2, indoorRuns: 0 },
    { month: "2026-08", medianSecPerKm: 410, runs: 11, indoorRuns: 4 },
  ],
  fieldTests: [],
  thresholdSuggestion: null,
  durability: {
    acuteLoad: 0,
    chronicLoad: 0,
    acwr: null,
    monotony: null,
    weeklyStrain: null,
    impactStreakDays: 0,
    restDaysLast7: 7,
    daysOfLog: 0,
    days: [],
    steps: [],
  },
  weeklyVolume: [{ weekStart: "2026-08-24", minutes: 85 }],
  dailyVolume: Array.from({ length: 28 }, (_, i) => ({
    date: `2026-08-${String(i + 1).padStart(2, "0")}`,
    minutes: i === 27 ? 45 : i === 20 ? 70 : 0,
  })),
  strengthTrend: [
    { date: "2026-08-19", exercise: "Bench Press (Barbell)", e1RmKg: 89 },
  ],
  trainingPaces: [
    {
      zone: "E",
      name: "Easy",
      purpose: "aerobic base",
      fastSecPerKm: 340,
      slowSecPerKm: 400,
      kmhLow: 8.6,
      kmhHigh: 10.1,
    },
  ],
  highlights: [
    {
      kind: "aerobic-gain",
      headline: "Aerobic base up 8% month over month",
      evidence: "Median HR-normalized pace 7:27/km -> 6:50/km (2 -> 11 runs).",
      positive: true,
    },
  ],
  measuredDose: {
    easyHours: 3.1,
    thresholdHours: 0.3,
    intervalHours: 0.1,
    strengthHours: 1.2,
    runningHours: 3.5,
    strain: 5.9,
    easyShare: 0.886,
    zones: [
      { zone: "Easy", hours: 3.1, strain: 3.1, marginalVdotPerHour: 1.58 },
      {
        zone: "Threshold",
        hours: 0.3,
        strain: 0.75,
        marginalVdotPerHour: 2.22,
      },
      { zone: "Interval", hours: 0.1, strain: 0.45, marginalVdotPerHour: 2.85 },
      { zone: "Strength", hours: 1.2, strain: 1.8, marginalVdotPerHour: 0.48 },
    ],
  },
  measuredDoseSteps: [
    {
      label: "Your current week, from the log",
      expression: "18 sessions over 8 weeks",
      value: "3.1 h easy, 0.3 h threshold",
      citationId: "daniels-vdot",
    },
  ],
  deficiencySpread: 0.147,
  activityCount: 25,
  readiness: {
    ruck: {
      referenceLoadKg: 20.41,
      ruckEfficiency: 0.67,
      trend: [],
      marches: [],
      predictedTwelveMileAt45Seconds: null,
      predictedTwelveMileAt35Seconds: null,
      rucksWithoutLoad: 0,
      steps: [],
    },
    calisthenics: { latest: [], history: [] },
    body: {
      points: [],
      latestBodyFatPercent: null,
      latestLeanMassKg: null,
      cohortRateByBodyFat: null,
      cohortRateByLeanMass: null,
    },
    aftResults: [],
  },
};

describe("FitnessPanel", () => {
  it("explains an unconfigured deployment instead of erroring", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn().mockResolvedValue(
        json({
          configured: false,
          signedIn: false,
          hevyApi: false,
          intervalsIcu: false,
        }),
      ),
    );

    mount();

    await screen.findByText(/not set up on this deployment/i);
  });

  it("offers sign-in and nothing else to the signed-out", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn().mockResolvedValue(
        json({
          configured: true,
          signedIn: false,
          hevyApi: false,
          intervalsIcu: false,
        }),
      ),
    );

    mount();

    const button = await screen.findByRole("link", {
      name: /sign in with google/i,
    });
    expect(button.getAttribute("href")).toContain("returnUrl=/fitness");
    // No data was fetched for a stranger.
    expect(vi.mocked(fetch)).toHaveBeenCalledTimes(1);
  });

  it("leads with the findings and keeps the deficiency verdict in its trend", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn().mockImplementation((url: RequestInfo | URL) => {
        const path = String(url);
        if (path.includes("/api/fitness/me")) {
          return Promise.resolve(
            json({
              configured: true,
              signedIn: true,
              hevyApi: false,
              intervalsIcu: false,
            }),
          );
        }
        if (path.includes("/api/fitness/summary")) {
          return Promise.resolve(json(emptySummary));
        }
        return Promise.reject(new Error(`unexpected ${path}`));
      }),
    );

    mount("/fitness?tab=training");

    // The Training tab's sections start closed. Its trends open on a tap.
    const training = await screen.findByRole("button", {
      name: "This week and your trends",
    });
    expect(training.getAttribute("aria-expanded")).toBe("false");
    fireEvent.click(training);
    await screen.findByText(/aerobic base up 8%/i);
    expect(screen.queryByText(/over the 10% deficiency line/i)).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: /easy pace at/i }));
    await screen.findByText(/over the 10% deficiency line/i);
    // The paces are a calculator. They sit on the Calculators tab, beside
    // the run time forecast and the pace calculator.
    expect(screen.queryByText(/training paces \(daniels\)/i)).toBeNull();

    fireEvent.click(screen.getByRole("tab", { name: "Calculators" }));
    // Every section on a tab of several starts closed, its heading in view.
    for (const name of [
      "Run time forecast",
      "Pace calculator",
      "Today's training paces (Daniels)",
      "Race paces",
      "Pace scale",
      "Good times",
    ]) {
      const heading = await screen.findByRole("button", { name });
      expect(heading.getAttribute("aria-expanded")).toBe("false");
    }
    expect(screen.queryByRole("region", { name: "Pace scale" })).toBeNull();
    const paces = screen.getByRole("button", {
      name: "Today's training paces (Daniels)",
    });
    expect(paces.getAttribute("aria-expanded")).toBe("false");
    fireEvent.click(paces);
    // The band is invented. It reads faster end first.
    await screen.findByText(/5:40\/km to 6:40\/km/);
    // No incline is saved, so the speeds are for 1%: 3600 / 400 / 1.045.
    screen.getByText(/10\.1 to 8\.6 km\/h/);
    expect(paces.getAttribute("aria-expanded")).toBe("true");

    fireEvent.click(screen.getByRole("tab", { name: "Data" }));
    expect(
      screen
        .getByRole("button", { name: "Thresholds and treadmill incline" })
        .getAttribute("aria-expanded"),
    ).toBe("false");

    await waitFor(() => {
      expect(screen.getAllByRole("tab").map((tab) => tab.textContent)).toEqual([
        "Goals",
        "Training",
        "Calculators",
        "Data",
        "Sources",
      ]);
    });
  });

  it("opens the section named in the address", async () => {
    mockOwner();
    mount("/fitness?tab=training&open=tests");
    const tests = await screen.findByRole("button", {
      name: "How to run a threshold test",
    });
    expect(tests.getAttribute("aria-expanded")).toBe("true");
    // The link is spent, so a refresh of this address starts closed.
    expect(address()).toBe("/fitness?tab=training");
  });

  it("starts every section closed after a refresh, whatever was open", async () => {
    // Neb, 2026-12-29: sections stayed open across visits, from the browser's
    // storage and from the address. A browser that still holds the old
    // storage starts closed too.
    localStorage.setItem(
      "fitness.openParts",
      JSON.stringify({ "training/trends": true, "calculators/scale": true }),
    );
    mockOwner();
    mount("/fitness?tab=calculators");
    const good = await screen.findByRole("button", { name: "Good times" });
    fireEvent.click(good);
    expect(good.getAttribute("aria-expanded")).toBe("true");
    const left = address();
    expect(left).toBe("/fitness?tab=calculators");
    cleanup();

    mount(left);
    await screen.findByRole("button", { name: "Good times" });
    fireEvent.click(screen.getByRole("tab", { name: "Training" }));
    fireEvent.click(screen.getByRole("tab", { name: "Data" }));
    const headings = Array.from(
      document.querySelectorAll('[id^="part-"][aria-expanded]'),
    );
    expect(headings).toHaveLength(17);
    expect(
      headings
        .filter((h) => h.getAttribute("aria-expanded") !== "false")
        .map((h) => h.textContent),
    ).toEqual(["Daniels plan"]);
    localStorage.clear();
  });

  it("puts the Daniels plan first, open in its own section box, then the trends and the routes", async () => {
    // Neb, 2026-12-29: the plan, then trends, then routes on his watch.
    mockOwner();
    mount("/fitness?tab=training");
    await screen.findByRole("button", { name: "This week and your trends" });
    const headings = Array.from(
      document.querySelectorAll<HTMLElement>(
        '[id^="part-training-"][aria-expanded]',
      ),
    );
    // Neb, 2026-12-30: the plan sits in the same section box as the rest.
    expect(headings.map((heading) => heading.textContent)).toEqual([
      "Daniels plan",
      "This week and your trends",
      "Routes on your watch",
      "Plan research: 2-mile and 5K",
      "Lessons learned",
      "How to run a threshold test",
    ]);
    expect(headings[0].id).toBe("part-training-daniels-header");
    expect(
      headings.map((heading) => heading.getAttribute("aria-expanded")),
    ).toEqual(["true", "false", "false", "false", "false", "false"]);
    fireEvent.click(headings[0]);
    expect(headings[0].getAttribute("aria-expanded")).toBe("false");
  });

  it("opens the good times on the Calculators tab", async () => {
    mockOwner();
    mount("/fitness?tab=calculators&open=benchmarks");
    const good = await screen.findByRole("button", { name: "Good times" });
    expect(good.getAttribute("aria-expanded")).toBe("true");
    await screen.findByRole("region", { name: "Good times table" });
  });

  it("scrolls to a linked section that is already open, and never on a click", async () => {
    // Part reads the browser's own hash, so this mounts the real router.
    const scrolled: string[] = [];
    Element.prototype.scrollIntoView = function () {
      scrolled.push(this.id);
    };
    window.history.replaceState(null, "", "/fitness?tab=calculators");
    try {
      mockOwner();
      render(
        <BrowserRouter>
          <FitnessPanel />
        </BrowserRouter>,
      );
      const calculator = await screen.findByRole("button", {
        name: "Pace calculator",
      });
      fireEvent.click(calculator);
      fireEvent.click(screen.getByRole("button", { name: "Good times" }));
      const link = await screen.findByRole("link", { name: "Pace calculator" });
      expect(calculator.getAttribute("aria-expanded")).toBe("true");
      expect(scrolled).toEqual([]);

      for (let click = 1; click <= 2; click++) {
        scrolled.length = 0;
        fireEvent.click(link);
        await waitFor(() =>
          expect(scrolled).toContain("part-calculators-calculator-header"),
        );
        expect(calculator.getAttribute("aria-expanded")).toBe("true");
      }

      // The link's hash is spent by the first section opened by hand.
      await waitFor(() =>
        expect(window.location.search).toBe("?tab=calculators"),
      );
      scrolled.length = 0;
      fireEvent.click(screen.getByRole("button", { name: "Pace scale" }));
      await waitFor(() => expect(window.location.hash).toBe(""));
      expect(scrolled).toEqual([]);
    } finally {
      Reflect.deleteProperty(Element.prototype, "scrollIntoView");
      window.history.replaceState(null, "", "/");
    }
  });

  it("asks for the run goals when the Calculators tab opens, before its section", async () => {
    mockOwner();
    mount("/fitness?tab=calculators");
    const calculator = await screen.findByRole("button", {
      name: "Pace calculator",
    });
    expect(calculator.getAttribute("aria-expanded")).toBe("false");
    const asked = () =>
      vi
        .mocked(fetch)
        .mock.calls.filter(([url]) => String(url) === "/api/fitness/goals");
    await waitFor(() => expect(asked().length).toBe(1));
    fireEvent.click(calculator);
    // The goals did not answer here, and the calculator still opens.
    await screen.findByLabelText("Race time");
    expect(asked().length).toBe(1);
  });

  /** The owner, a summary at one VDOT, and a plan that says which VDOT it used. */
  function mockVdots(summaryVdot: () => number, planVdot: () => number) {
    const asked = { summary: 0, plan: 0 };
    vi.stubGlobal(
      "fetch",
      vi.fn((input: RequestInfo) => {
        const url = String(input);
        if (url.endsWith("/me")) {
          return Promise.resolve(
            json({
              configured: true,
              signedIn: true,
              hevyApi: false,
              intervalsIcu: true,
            }),
          );
        }
        if (url.endsWith("/summary")) {
          asked.summary += 1;
          return Promise.resolve(
            json({
              ...emptySummary,
              settings: { ...emptySummary.settings, startVdot: summaryVdot() },
            }),
          );
        }
        if (url.includes("/api/fitness/plan")) {
          asked.plan += 1;
          return Promise.resolve(
            json({
              configured: true,
              runs: [],
              vdot: planVdot(),
              gradePercent: 1,
            }),
          );
        }
        return Promise.reject(new Error(`unexpected ${url}`));
      }),
    );
    return asked;
  }

  it("reads the week and the pace table again when they come from two VDOTs", async () => {
    // Neb, 2026-12-31: the week and the table on one page gave two speeds for
    // Easy. Each answer names the VDOT it was made from. The first summary
    // here is an older page than the plan, so the panel asks for both again.
    const asked = mockVdots(
      () => (asked.summary === 1 ? 37 : 39),
      () => 39,
    );
    mount("/fitness");
    await waitFor(() => expect(asked.summary).toBe(2));
    await waitFor(() => expect(asked.plan).toBe(2));
    // The second answers agree, and it asks no more.
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(asked).toEqual({ summary: 2, plan: 2 });
  });

  it("asks once more and stops when the two VDOTs never agree", async () => {
    const asked = mockVdots(
      () => 37,
      () => 39,
    );
    mount("/fitness");
    await waitFor(() => expect(asked.plan).toBe(2));
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(asked).toEqual({ summary: 2, plan: 2 });
  });

  it("asks once when the week and the pace table come from one VDOT", async () => {
    const asked = mockVdots(
      () => 37,
      () => 37,
    );
    mount("/fitness");
    await waitFor(() => expect(asked.plan).toBe(1));
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(asked).toEqual({ summary: 1, plan: 1 });
  });

  it("keeps the console standing when a refresh fails", async () => {
    // The bug: one latch, checked before everything, meant a single failed
    // summary fetch replaced the whole console (tabs, charts, the lot) with
    // "the service did not answer", discarding data already on screen. The
    // fix that rebuilt the dashboard after an import made three more ways to
    // trip it.
    let summaryCalls = 0;
    vi.stubGlobal(
      "fetch",
      vi.fn((input: RequestInfo) => {
        const url = String(input);
        if (url.endsWith("/me")) {
          return Promise.resolve(
            json({
              configured: true,
              signedIn: true,
              hevyApi: false,
              intervalsIcu: false,
            }),
          );
        }
        if (url.endsWith("/summary")) {
          summaryCalls += 1;
          return summaryCalls === 1
            ? Promise.resolve(json(emptySummary))
            : Promise.resolve(new Response("boom", { status: 503 }));
        }
        return Promise.resolve(json({ activities: [], total: 0, limit: 50 }));
      }),
    );

    mount("/fitness?tab=data");
    await screen.findByRole("tab", { name: "Data" });

    // A later refresh fails.
    fireEvent.click(screen.getByRole("tab", { name: "Training" }));
    await waitFor(() => expect(summaryCalls).toBeGreaterThan(0));

    // Whatever else happens, the tabs are still there to click.
    expect(screen.getByRole("tab", { name: "Data" })).toBeTruthy();
  });

  it("rereads the summary and the plan when the page is shown again", async () => {
    // On 2027-01-01 a Training page left open in a second tab kept the old
    // VDOT after a race was entered in the first. Only a save in the same
    // tab asked the server again.
    const calls = { summary: 0, plan: 0 };
    vi.stubGlobal(
      "fetch",
      vi.fn((input: RequestInfo) => {
        const url = String(input);
        if (url.endsWith("/me")) {
          return Promise.resolve(
            json({
              configured: true,
              signedIn: true,
              hevyApi: false,
              intervalsIcu: false,
            }),
          );
        }
        if (url.endsWith("/summary")) {
          calls.summary += 1;
          return Promise.resolve(json(emptySummary));
        }
        if (url.includes("/api/fitness/plan")) {
          calls.plan += 1;
          return Promise.resolve(json({ configured: false, runs: [] }));
        }
        return Promise.resolve(json({ activities: [], total: 0, limit: 50 }));
      }),
    );

    mount("/fitness?tab=data");
    await screen.findByRole("tab", { name: "Data" });
    await waitFor(() => expect(calls).toEqual({ summary: 1, plan: 1 }));

    // Hidden, it asks for nothing.
    const state = vi
      .spyOn(document, "visibilityState", "get")
      .mockReturnValue("hidden");
    document.dispatchEvent(new Event("visibilitychange"));
    state.mockReturnValue("visible");
    document.dispatchEvent(new Event("visibilitychange"));

    await waitFor(() => expect(calls).toEqual({ summary: 2, plan: 2 }));
    // The tabs never left the screen for it.
    expect(screen.getByRole("tab", { name: "Data" })).toBeTruthy();
  });

  it("says the calendar matches once a page shown again finds the write done", async () => {
    // The server writes the calendar up to 10 minutes after a race, while the
    // page may be in the background.
    let written = false;
    vi.stubGlobal(
      "fetch",
      vi.fn((input: RequestInfo) => {
        const url = String(input);
        if (url.endsWith("/me")) {
          return Promise.resolve(
            json({
              configured: true,
              signedIn: true,
              hevyApi: false,
              intervalsIcu: true,
            }),
          );
        }
        if (url.endsWith("/summary")) {
          return Promise.resolve(json(emptySummary));
        }
        if (url.includes("/api/fitness/plan")) {
          return Promise.resolve(
            json({
              configured: true,
              runs: twoWeeks,
              vdot: emptySummary.settings.startVdot,
              gradePercent: 1,
              behind: written
                ? lag()
                : lag({
                    runs: 4,
                    was: easyStep(0, "Easy"),
                    gives: fasterEasy,
                    now: fasterEasy,
                  }),
              writes: true,
            }),
          );
        }
        return Promise.resolve(json({ activities: [], total: 0, limit: 50 }));
      }),
    );

    mount("/fitness?tab=training");
    const part = await screen.findByRole("button", {
      name: "Paces on the calendar",
    });
    fireEvent.click(part);
    const words = () => part.parentElement?.parentElement?.textContent ?? "";
    expect(words()).toContain("on 4 runs from today on.");

    written = true;
    vi.spyOn(document, "visibilityState", "get").mockReturnValue("visible");
    document.dispatchEvent(new Event("visibilitychange"));
    await waitFor(() =>
      expect(words()).toContain("The calendar's paces match your VDOT today"),
    );
    expect(part.getAttribute("aria-expanded")).toBe("true");
  });

  it("opens the tab named in the address, so a reload comes back to it", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn().mockImplementation((url: RequestInfo | URL) => {
        const path = String(url);
        if (path.includes("/api/fitness/me")) {
          return Promise.resolve(
            json({
              configured: true,
              signedIn: true,
              hevyApi: false,
              intervalsIcu: false,
            }),
          );
        }
        if (path.includes("/api/fitness/summary")) {
          return Promise.resolve(json(emptySummary));
        }
        return Promise.resolve(json({ activities: [], total: 0, limit: 50 }));
      }),
    );

    mount("/fitness?tab=log");

    // An address from an earlier layout lands where its content went.
    const dataTab = await screen.findByRole("tab", { name: "Data" });
    expect(dataTab.getAttribute("aria-selected")).toBe("true");
  });

  it("asks for sign-in again when the session goes, rather than blaming the server", async () => {
    let summaryCalls = 0;
    vi.stubGlobal(
      "fetch",
      vi.fn((input: RequestInfo) => {
        const url = String(input);
        if (url.endsWith("/me")) {
          return Promise.resolve(
            json({
              configured: true,
              signedIn: true,
              hevyApi: false,
              intervalsIcu: false,
            }),
          );
        }
        if (url.endsWith("/summary")) {
          summaryCalls += 1;
          return summaryCalls === 1
            ? Promise.resolve(json(emptySummary))
            : Promise.resolve(new Response("", { status: 401 }));
        }
        return Promise.resolve(json({ activities: [], total: 0, limit: 50 }));
      }),
    );

    mount("/fitness?tab=data");
    await screen.findByRole("tab", { name: "Data" });
  });
});

describe("FitnessPanel opening", () => {
  it("opens on the goals, the first tab", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn().mockImplementation((url: RequestInfo | URL) => {
        const path = String(url);
        if (path.includes("/api/fitness/me")) {
          return Promise.resolve(
            json({
              configured: true,
              signedIn: true,
              hevyApi: false,
              intervalsIcu: false,
            }),
          );
        }
        if (path.includes("/api/fitness/summary"))
          return Promise.resolve(json(emptySummary));
        if (path.includes("/api/fitness/goals")) {
          return Promise.resolve(
            json({
              source: {
                origin: "file",
                configured: true,
                connected: true,
                readAt: null,
                modified: null,
                error: null,
                sheetName: "goals",
              },
              dueOn: "2027-12-31",
              weeklyHours: 7,
              weekBasis: "the profile's hours",
              sections: [],
            }),
          );
        }
        return Promise.reject(new Error(`unexpected ${path}`));
      }),
    );

    mount();

    const tabs = await screen.findAllByRole("tab");
    expect(tabs[0].textContent).toBe("Goals");
    expect(tabs[0].getAttribute("aria-selected")).toBe("true");
    expect(
      await screen.findByText(/Every goal is due Fri, Dec 31, 2027/),
    ).toBeTruthy();
  });
});
