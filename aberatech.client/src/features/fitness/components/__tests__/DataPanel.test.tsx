// @vitest-environment jsdom
/**
 * Bringing data in, from the user's chair.
 *
 * The page used to make you say which of three buttons your download was, and
 * the file Garmin actually emails (the "Export Your Data" archive) matched
 * none of them. There is one door now, so what matters from out here is that a
 * file goes to it untouched and the page reports back what the server made of
 * it.
 */

import {
  act,
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { afterEach, beforeAll, describe, expect, it, vi } from "vitest";
import type { SettingsDto, SourceStatus } from "../../core/api";
import DataPanel from "../DataPanel";

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

const settings: SettingsDto = {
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
};

function json(body: unknown, ok = true): Response {
  return new Response(JSON.stringify(body), {
    status: ok ? 200 : 400,
    headers: { "Content-Type": "application/json" },
  });
}

/** Answers /activities, and lets each test say what the import returns. */
function stubFetch(
  reply: (request: Request) => Response,
  page: { activities: unknown[]; total: number; limit: number } = {
    activities: [],
    total: 0,
    limit: 50,
  },
  appleHealth: {
    configured: boolean;
    connected: boolean;
    lastRunAt: string | null;
    lastSyncedAt: string | null;
    lastOutcome: string | null;
  } = {
    configured: true,
    connected: false,
    lastRunAt: null,
    lastSyncedAt: null,
    lastOutcome: null,
  },
  appleHealthFood: typeof appleHealth | null = null,
) {
  const calls: Request[] = [];
  vi.stubGlobal(
    "fetch",
    vi.fn((input: RequestInfo, init?: RequestInit) => {
      // A jsdom File is not a body the Node Request can read. From jsdom
      // 30.1 the constructor throws on it. The upload tests assert the route
      // and the method, so a File body is left off the record.
      const request = new Request(
        typeof input === "string" ? `http://localhost${input}` : input,
        init?.body instanceof File ? { ...init, body: undefined } : init,
      );
      calls.push(request);
      if (request.url.endsWith("/api/fitness/ingest")) {
        return Promise.resolve(
          json({
            hevy: {
              configured: false,
              connected: false,
              lastRunAt: null,
              lastSyncedAt: null,
              lastOutcome: null,
            },
            intervalsIcu: {
              configured: false,
              connected: false,
              lastRunAt: null,
              lastSyncedAt: null,
              lastOutcome: null,
            },
            appleHealth: appleHealth,
            appleHealthFood: appleHealthFood,
          }),
        );
      }
      if (request.url.endsWith("/api/fitness/activities")) {
        return Promise.resolve(json(page));
      }
      return Promise.resolve(reply(request));
    }),
  );
  return calls;
}

function mount(onDataChanged: () => void = () => {}) {
  return render(
    <DataPanel
      hevyApi={false}
      settings={settings}
      onDataChanged={onDataChanged}
    />,
  );
}

function pick(container: HTMLElement, file: File) {
  const input = container.querySelector<HTMLInputElement>('input[type="file"]');
  if (!input) throw new Error("no file input on the panel");
  fireEvent.change(input, { target: { files: [file] } });
}

// The worker's first MUI mount pays a one-time emotion cost that can blow the
// first timed test's budget under CI load. Same rehearsal as AppAppBar.
beforeAll(() => {
  stubFetch(() => json({}));
  mount();
  cleanup();
}, 30_000);

describe("weigh-ins from the iPhone", () => {
  const empty = { activities: [], total: 0, limit: 50 };

  it("warns when the phone has not reported for two days", async () => {
    const quiet = new Date(Date.now() - 3 * 86_400_000).toISOString();
    stubFetch(() => json({}), empty, {
      configured: true,
      connected: true,
      lastRunAt: quiet,
      lastSyncedAt: quiet,
      lastOutcome: "1 new, 29 already here. Newest weigh-in 2026-11-21.",
    });
    mount();

    expect(await screen.findByText("phone quiet")).toBeTruthy();
    expect(
      (await screen.findByTestId("apple-health-status")).textContent,
    ).toContain("Newest weigh-in 2026-11-21");
  });

  it("says what the phone last sent for the weigh-ins and for the food", async () => {
    const recent = new Date(Date.now() - 3_600_000).toISOString();
    const report = (lastOutcome: string) => ({
      configured: true,
      connected: true,
      lastRunAt: recent,
      lastSyncedAt: recent,
      lastOutcome,
    });
    stubFetch(
      () => json({}),
      empty,
      report("0 new, 9 already here. Newest weigh-in 2026-11-21."),
      report("1 new, 29 already here. Newest day 2026-11-20."),
    );
    mount();

    expect(
      (await screen.findByTestId("apple-health-status")).textContent,
    ).toMatch(/^Weigh-ins\. Last sync .*Newest weigh-in 2026-11-21\.$/);
    expect(
      (await screen.findByTestId("apple-health-food-status")).textContent,
    ).toMatch(/^Food\. Last sync .*Newest day 2026-11-20\.$/);
  });

  it("shows a recent report as working", async () => {
    const recent = new Date(Date.now() - 3_600_000).toISOString();
    stubFetch(() => json({}), empty, {
      configured: true,
      connected: true,
      lastRunAt: recent,
      lastSyncedAt: recent,
      lastOutcome: "Up to date.",
    });
    mount();

    expect(await screen.findByText("from iPhone")).toBeTruthy();
    expect(screen.queryByText("phone quiet")).toBeNull();
  });
});

describe("bringing data in", () => {
  it("posts whatever file it is given to the one import route", async () => {
    const calls = stubFetch(() =>
      json({
        kind: "Garmin export archive",
        parsed: 28,
        added: 28,
        skipped: 0,
        superseded: 0,
      }),
    );
    const { container } = mount();

    pick(container, new File(["PK"], "garmin-export.zip"));

    await waitFor(() => {
      expect(
        calls.some((call) => call.url.endsWith("/api/fitness/import")),
      ).toBe(true);
    });

    // No kind in the path and none in the body: the bytes decide, not the page.
    const upload = calls.find((call) =>
      call.url.endsWith("/api/fitness/import"),
    );
    expect(upload?.method).toBe("POST");
  });

  it("reports what the server made of the file", async () => {
    stubFetch(() =>
      json({
        kind: "Garmin export archive",
        parsed: 28,
        added: 28,
        skipped: 0,
        superseded: 0,
      }),
    );
    const { container } = mount();

    pick(container, new File(["PK"], "garmin-export.zip"));

    await waitFor(() => {
      expect(
        screen.getByText(/Garmin export archive\): 28 activities, 28 new/),
      ).toBeTruthy();
    });
  });

  it("tells the page to rebuild the dashboard, not just the list below", async () => {
    // The bug this guards: an import refreshed the activity table on this tab
    // and nothing else, so the Dashboard (built once when the page loaded)
    // went on showing the state of things before the upload. The rows were
    // visibly there and the charts said there was nothing.
    const onDataChanged = vi.fn();
    stubFetch(() =>
      json({
        kind: "Garmin export archive",
        parsed: 28,
        added: 28,
        skipped: 0,
        superseded: 0,
      }),
    );
    const { container } = mount(onDataChanged);

    pick(container, new File(["PK"], "garmin-export.zip"));

    await waitFor(() => expect(onDataChanged).toHaveBeenCalled());
  });

  it("rebuilds it even when the file added nothing new", async () => {
    // Re-uploading the archive adds nothing, but a supersede still changes
    // what the charts should say.
    const onDataChanged = vi.fn();
    stubFetch(() =>
      json({
        kind: "Garmin export archive",
        parsed: 28,
        added: 0,
        skipped: 0,
        superseded: 28,
      }),
    );
    const { container } = mount(onDataChanged);

    pick(container, new File(["PK"], "garmin-export.zip"));

    await waitFor(() => expect(onDataChanged).toHaveBeenCalled());
  });

  it("shows the server's own words when a file is not one it reads", async () => {
    stubFetch(
      () =>
        new Response("Nothing importable in that file.", {
          status: 400,
        }),
    );
    const { container } = mount();

    pick(container, new File(["nope"], "holiday-photo.jpg"));

    await waitFor(() => {
      expect(screen.getByText(/Nothing importable in that file/)).toBeTruthy();
    });
  });
  it("says how much of the history the table is showing", async () => {
    // It always showed the newest fifty and never said so, which made a
    // truncated list read as the whole log.
    stubFetch(() => json({}), {
      activities: [],
      total: 214,
      limit: 50,
    });
    mount();

    await waitFor(() =>
      expect(screen.getByText(/The newest 0 of 214/)).toBeTruthy(),
    );
  });

  // The list is read when the tab opens and again after an import. On
  // 2027-01-01 the first answer came last and put the empty list back.
  const imported = {
    id: "row-1",
    source: "csv",
    startedAt: "2026-12-29T03:17:00Z",
    sport: "run",
    name: "Morning run",
    distanceMeters: 5000,
    durationSeconds: 1500,
    averageHr: 150,
  };

  function holdActivityReads() {
    const reads: ((response: Response) => void)[] = [];
    vi.stubGlobal(
      "fetch",
      vi.fn((input: RequestInfo) => {
        const url = String(input);
        if (url.endsWith("/api/fitness/activities"))
          return new Promise<Response>((resolve) => reads.push(resolve));
        if (url.endsWith("/api/fitness/import"))
          return Promise.resolve(
            json({
              kind: "activities CSV",
              parsed: 1,
              added: 1,
              skipped: 0,
              superseded: 0,
            }),
          );
        return Promise.resolve(json({}));
      }),
    );
    return reads;
  }

  it("keeps the imported run when the first read answers last", async () => {
    const reads = holdActivityReads();
    const { container } = mount();
    pick(container, new File(["x"], "activities.csv"));
    await waitFor(() => expect(reads).toHaveLength(2));

    reads[1](json({ activities: [imported], total: 1, limit: 50 }));
    await screen.findByText("1 in total.");
    await act(async () => {
      reads[0](json({ activities: [], total: 0, limit: 50 }));
    });

    expect(screen.getByText("1 in total.")).toBeTruthy();
    expect(screen.getByText("Morning run")).toBeTruthy();
  });

  it("keeps the list and says so when a later read fails", async () => {
    const reads = holdActivityReads();
    const { container } = mount();
    reads[0](json({ activities: [imported], total: 1, limit: 50 }));
    await screen.findByText("1 in total.");

    pick(container, new File(["x"], "activities.csv"));
    await waitFor(() => expect(reads).toHaveLength(2));
    reads[1](json({}, false));

    expect(
      await screen.findByText(/^The list could not be read\./),
    ).toBeTruthy();
    expect(screen.getByText("Morning run")).toBeTruthy();
  });

  it("does not call the log empty before or after a read that failed", async () => {
    const reads = holdActivityReads();
    mount();
    expect(screen.queryByText("Nothing imported yet.")).toBeNull();
    reads[0](json({}, false));

    expect(
      await screen.findByText(/^The list could not be read\./),
    ).toBeTruthy();
    expect(screen.queryByText("Nothing imported yet.")).toBeNull();
  });

  it("can take a wrong row back out", async () => {
    const row = {
      id: "3f2504e0-4f89-11d3-9a0c-0305e82c3301",
      source: "garmin-export",
      startedAt: "2026-08-27T03:57:36Z",
      sport: "run",
      name: "Treadmill Running",
      distanceMeters: 3020,
      durationSeconds: 1200,
      averageHr: 153,
    };
    const calls = stubFetch(() => json({}), {
      activities: [row],
      total: 1,
      limit: 50,
    });
    vi.spyOn(window, "confirm").mockReturnValue(true);
    mount();

    const remove = await screen.findByRole("button", { name: /^Remove / });
    fireEvent.click(remove);

    await waitFor(() => {
      const del = calls.find((call) => call.method === "DELETE");
      expect(del?.url).toContain(`/api/fitness/activities/${row.id}`);
    });
  });

  it("drops a row that a sync already took out", async () => {
    let gone = false;
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo, init?: RequestInit) => {
        if (init?.method === "DELETE") {
          gone = true;
          return new Response(null, { status: 404 });
        }
        return String(input).endsWith("/api/fitness/activities")
          ? json({
              activities: gone ? [] : [imported],
              total: gone ? 0 : 1,
              limit: 50,
            })
          : json({});
      }),
    );
    vi.stubGlobal("confirm", () => true);
    mount();

    fireEvent.click(await screen.findByRole("button", { name: /^Remove / }));

    await screen.findByText("Nothing imported yet.");
    expect(screen.queryByText("Morning run")).toBeNull();
  });
});

describe("the Withings scale", () => {
  const idle: SourceStatus = {
    configured: true,
    connected: false,
    lastRunAt: null,
    lastSyncedAt: null,
    lastOutcome: null,
  };

  function stubIngest(withings: SourceStatus, loseIt?: SourceStatus) {
    const calls: string[] = [];
    vi.stubGlobal(
      "fetch",
      vi.fn((input: RequestInfo, init?: RequestInit) => {
        const url = String(input);
        calls.push(`${init?.method ?? "GET"} ${url}`);
        if (url.endsWith("/api/fitness/ingest")) {
          return Promise.resolve(
            json({
              hevy: { ...idle, configured: false },
              intervalsIcu: { ...idle, configured: false },
              appleHealth: idle,
              withings,
              loseIt: loseIt ?? null,
            }),
          );
        }
        if (url.endsWith("/api/fitness/activities")) {
          return Promise.resolve(json({ activities: [], total: 0, limit: 50 }));
        }
        if (url.endsWith("/api/fitness/body-fat-calibration")) {
          return Promise.resolve(json({ scans: [], offset: null }));
        }
        return Promise.resolve(json({ fetched: 1, added: 1 }));
      }),
    );
    return calls;
  }

  function mountWithings() {
    return render(
      <DataPanel
        hevyApi={false}
        settings={settings}
        onDataChanged={() => {}}
      />,
    );
  }

  it("says the dev box reads the scale, with nothing to connect", async () => {
    stubIngest(idle);
    mountWithings();

    const status = await screen.findByTestId("withings-status");
    expect(status.textContent).toContain(
      "The dev box reads weight and body fat from your Withings account at most once a day",
    );
    expect(screen.queryByRole("link", { name: /Connect Withings/ })).toBeNull();
    expect(screen.queryByRole("button", { name: /Withings/ })).toBeNull();
  });

  it("shows the box's last read of the scale once one has worked", async () => {
    stubIngest({
      configured: true,
      connected: true,
      lastRunAt: new Date().toISOString(),
      lastSyncedAt: new Date().toISOString(),
      lastOutcome:
        "1 new or changed, 0 already here. Newest weigh-in 2026-12-17.",
    });
    mountWithings();

    expect(
      (await screen.findByTestId("withings-status")).textContent,
    ).toContain("Newest weigh-in 2026-12-17.");
    expect(screen.getByTestId("withings-status").textContent).not.toContain(
      "..",
    );
    expect(screen.getByText("daily")).toBeTruthy();
  });

  it("says how the Lose It plan is read before the first read", async () => {
    stubIngest(idle);
    mountWithings();

    const status = await screen.findByTestId("loseit-status");
    expect(status.textContent).toContain("at most once a day");
    // The scale and the plan, neither read yet.
    expect(screen.getAllByText("not read yet")).toHaveLength(2);
  });

  it("shows the last Lose It read once one has worked", async () => {
    stubIngest(idle, {
      configured: true,
      connected: true,
      lastRunAt: new Date().toISOString(),
      lastSyncedAt: new Date().toISOString(),
      lastOutcome: "Plan from 2 Nov 2026: 0.68 kg a week to 71.7 kg.",
    });
    mountWithings();

    expect((await screen.findByTestId("loseit-status")).textContent).toContain(
      "0.68 kg a week to 71.7 kg",
    );
    expect(screen.getByText("daily")).toBeTruthy();
  });
});
