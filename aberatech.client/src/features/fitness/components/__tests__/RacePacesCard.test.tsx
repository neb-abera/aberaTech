// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { scrambledBands } from "../../core/__tests__/paces.fixture";
import type { Summary } from "../../core/api";
import type {
  RaceHeartRate,
  RacePaceRow,
  RacePaces,
} from "../../core/racePaces";
import RacePacesCard, { RACE_PACE_COLUMNS } from "../RacePacesCard";

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

// Every number here is invented. None is a person's.
function row(
  label: string,
  meters: number,
  seconds: number,
  percentVo2Max: number,
  zone: string,
  gap: string,
  heartRate: RaceHeartRate | null,
  inclinePercent = 1,
): RacePaceRow {
  const secPerKm = seconds / (meters / 1000);
  return {
    label,
    meters,
    seconds,
    secPerKm,
    beltKmh: 3600 / secPerKm / (1 + 4.5 * (inclinePercent / 100)),
    percentVo2Max,
    nearest: { zone, gap },
    heartRate,
    marathon: label === "Marathon",
  };
}

function answer(options: { max?: boolean; incline?: number } = {}): RacePaces {
  const max = options.max ?? true;
  const incline = options.incline ?? 1;
  const estimated = (average: number, peak: number): RaceHeartRate | null =>
    max ? { kind: "estimated", average, peak } : null;
  return {
    vdot: 50,
    inclinePercent: incline,
    maxHeartRate: max
      ? { value: 190, measuredOn: "2026-05-12", source: "highest recorded" }
      : null,
    ltHr: 172,
    aetHr: 150,
    rows: [
      row(
        "1,500 m",
        1500,
        280.4,
        108.2,
        "R",
        "slow edge of 2:55 to 3:07",
        max ? { kind: "above", average: 177, peak: 190 } : null,
        incline,
      ),
      row(
        "5 km",
        5000,
        1197,
        95.6,
        "I",
        "3 s per km slower",
        estimated(177, 186),
        incline,
      ),
      row(
        "5 mile",
        8046.72,
        1990,
        92.4,
        "LT",
        "6 s per km faster",
        { kind: "measured", average: 171, peak: 183 },
        incline,
      ),
      row(
        "Marathon",
        42195,
        11400,
        81.1,
        "M",
        "inside 4:25 to 4:50",
        estimated(166, 179),
        incline,
      ),
    ],
    steps: [
      {
        label: "Race time at each distance",
        expression: "the time whose VDOT is 50.0, found by bisection",
        value: "the Time column",
        citationId: "daniels-vdot",
      },
    ],
    sources: [
      {
        id: "esteve-lanao-race-heart-rate",
        claim: "Race heart rate falls as the race gets longer.",
        who: "Sport scientists.",
        work: "Heart rate in races",
        year: 2008,
        url: "https://doi.org/10.1371/journal.pone.0002943",
      },
    ],
  };
}

const summary = {
  settings: { startVdot: 50, ltSecondsPerKm: 270 },
  trainingPaces: scrambledBands,
  anchor: {
    vdot: 50,
    on: "2026-11-02",
    kind: "Recording",
    name: "Riverside 5 mile time trial",
    distanceMeters: 8046.72,
    seconds: 1990,
    altitudeMeters: null,
    floor: false,
    why: "the newest race",
  },
} as unknown as Summary;

function stub(body: RacePaces | { refuse: string }) {
  return vi.spyOn(globalThis, "fetch").mockImplementation(async () =>
    "refuse" in body
      ? new Response(body.refuse, { status: 500 })
      : new Response(JSON.stringify(body), {
          status: 200,
          headers: { "Content-Type": "application/json" },
        }),
  );
}

const table = () => screen.findByRole("table", { name: "Race paces" });

async function cells(label: string): Promise<string[]> {
  const found = within(await table())
    .getAllByRole("row")
    .find((r) => r.textContent?.startsWith(label)) as HTMLTableRowElement;
  return [...found.cells].map((c) => c.textContent ?? "");
}

describe("RacePacesCard", () => {
  it("asks the server once, with no query", async () => {
    const asked = stub(answer());
    render(<RacePacesCard summary={summary} />);
    await table();
    expect(asked).toHaveBeenCalledTimes(1);
    expect(String(asked.mock.calls[0][0])).toBe("/api/fitness/race-paces");
  });

  it("draws the seven columns, each with its meaning one tap away", async () => {
    stub(answer());
    render(<RacePacesCard summary={summary} />);
    const headings = within(await table())
      .getAllByRole("columnheader")
      .map((h) => h.textContent);
    expect(headings).toEqual([
      "Distance",
      "Time",
      "Per km",
      "km/h at 1%",
      "Heart rate, bpm",
      "% of VO2max",
      "Nearest training pace",
    ]);
    expect(RACE_PACE_COLUMNS).toHaveLength(7);
    for (const heading of headings) {
      fireEvent.click(
        screen.getByRole("button", { name: `What ${heading} means` }),
      );
      const tip = await screen.findByRole("tooltip");
      expect(tip.textContent?.length).toBeGreaterThan(20);
      fireEvent.click(document.body);
    }
    fireEvent.click(
      screen.getByRole("button", { name: "What Heart rate, bpm means" }),
    );
    expect((await screen.findByRole("tooltip")).textContent).toMatch(
      /Esteve-Lanao/,
    );
  });

  it("gives each race its time, pace, belt speed, and share of VO2max", async () => {
    stub(answer());
    render(<RacePacesCard summary={summary} />);
    // 1,197 s over 5 km is 239.4 s per km. The belt at 1% runs 1.045 times
    // slower: 3600 / 239.4 / 1.045 = 14.39 km/h.
    expect(await cells("5 km")).toEqual([
      "5 km",
      "19:57",
      "3:59",
      "14.4",
      "177 → 186 est.",
      "96%",
      "I 3 s per km slower",
    ]);
    expect((await cells("Marathon"))[0]).toBe("Marathon ‡");
    expect((await cells("Marathon"))[1]).toBe("3:10:00");
  });

  it("words the three kinds of heart rate apart", async () => {
    stub(answer());
    render(<RacePacesCard summary={summary} />);
    expect((await cells("1,500 m"))[4]).toBe(
      "above 177, near 190 at the finish est.",
    );
    expect((await cells("5 mile"))[4]).toBe("171 → 183 measured");
    expect((await cells("Marathon"))[4]).toBe("166 → 179 est.");
  });

  it("says where the fitness, the incline, and the max came from", async () => {
    stub(answer());
    render(<RacePacesCard summary={summary} />);
    await table();
    const intro = screen.getByText(/What to hold in a race/).textContent;
    expect(intro).toContain("run fresh and all out, at VDOT 50.0");
    expect(intro).toContain("Riverside 5 mile time trial on Nov 2, 2026");
    expect(intro).toContain(
      "The km/h is the treadmill speed at 1% incline that costs the same as the flat pace.",
    );
    expect(intro).toContain(
      "Heart rate is the race average, then the peak at the finish, from a max of 190 bpm (highest recorded, May 12, 2026).",
    );
    expect(intro).toContain("It settles near the average within 10 minutes.");
  });

  it("names the race by its name up to the first comma or bracket", async () => {
    stub(answer());
    const entered = {
      ...summary,
      anchor: {
        ...summary.anchor,
        kind: "Entered",
        name: "5 mile time trial, Riverside certified course (watch 33:10; GPS read 4.9 mi)",
      },
    } as unknown as Summary;
    render(<RacePacesCard summary={entered} />);
    await table();
    const intro = screen.getByText(/What to hold in a race/).textContent;
    expect(intro).toContain(
      "at VDOT 50.0 from the 5 mile time trial on Nov 2, 2026.",
    );
    expect(intro).not.toContain("Riverside");
  });

  it("closes with the thresholds and the marathon caveat", async () => {
    stub(answer());
    render(<RacePacesCard summary={summary} />);
    await table();
    screen.getByText(
      "Your thresholds: lactate threshold 4:30/km at 172 bpm. Aerobic threshold 150 bpm.",
    );
    screen.getByText(
      "‡ The marathon row assumes marathon training. It is an equivalent, and it is no race plan at your current weekly distance.",
    );
  });

  it("says so when no lactate threshold pace is logged", async () => {
    stub(answer());
    render(
      <RacePacesCard
        summary={{
          ...summary,
          settings: { ...summary.settings, ltSecondsPerKm: null },
        }}
      />,
    );
    await table();
    screen.getByText(
      "Your thresholds: lactate threshold 172 bpm, with no pace logged. Aerobic threshold 150 bpm.",
    );
  });

  it("names the saved incline in the heading and the intro", async () => {
    stub(answer({ incline: 2 }));
    render(<RacePacesCard summary={summary} />);
    const headings = within(await table())
      .getAllByRole("columnheader")
      .map((h) => h.textContent);
    expect(headings[3]).toBe("km/h at 2%");
    screen.getByText(/treadmill speed at 2% incline/);
    // 3600 / 239.4 / 1.09 = 13.80 km/h.
    expect((await cells("5 km"))[3]).toBe("13.8");
  });

  it("with no max logged, estimates nothing and says where to log one", async () => {
    stub(answer({ max: false }));
    render(<RacePacesCard summary={summary} />);
    const marathon = within(await table())
      .getAllByRole("row")
      .find((r) =>
        r.textContent?.startsWith("Marathon"),
      ) as HTMLTableRowElement;
    expect(marathon.cells[4].textContent).toBe("-");
    expect(marathon.cells[4].getAttribute("aria-label")).toBe("no value");
    // The anchor race's own recording still shows.
    expect((await cells("5 mile"))[4]).toBe("171 → 183 measured");
    const note = screen.getByText(/No max heart rate is logged/);
    expect(note.textContent).not.toContain("from a max of");
    const link = within(note).getByRole("link", { name: "Thresholds" });
    expect(link.getAttribute("href")).toBe("/fitness?tab=data&open=thresholds");
  });

  it("shows its arithmetic and its sources", async () => {
    stub(answer());
    render(<RacePacesCard summary={summary} />);
    await table();
    screen.getByRole("button", { name: "Show the math" });
    const source = screen.getByRole("link", {
      name: "Heart rate in races (2008)",
    });
    expect(source.getAttribute("href")).toBe(
      "https://doi.org/10.1371/journal.pone.0002943",
    );
  });

  it("says so when the server refuses", async () => {
    stub({ refuse: "The race paces could not be worked out." });
    render(<RacePacesCard summary={summary} />);
    const alert = await screen.findByRole("alert");
    expect(alert.textContent).toContain(
      "The race paces could not be worked out.",
    );
    expect(screen.queryByRole("table")).toBeNull();
  });

  it("refuses an answer that is not the table", async () => {
    vi.spyOn(globalThis, "fetch").mockImplementation(
      async () => new Response("<html></html>", { status: 200 }),
    );
    render(<RacePacesCard summary={summary} />);
    await screen.findByRole("alert");
    expect(screen.queryByRole("table")).toBeNull();
  });
});
