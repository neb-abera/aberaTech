// @vitest-environment jsdom
import { cleanup, render, screen, within } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { afterEach, describe, expect, it } from "vitest";
import {
  BENCHMARKS,
  formatMark,
  LEVELS,
  ordinal,
  paceOf,
  placeFor,
  ROAD_RACES,
} from "../../core/benchmarks";
import BenchmarksCard from "../BenchmarksCard";

afterEach(cleanup);

describe("benchmarks", () => {
  it("reads a time the way a results sheet prints it", () => {
    expect(formatMark(10.88)).toBe("10.88");
    expect(formatMark(48.96)).toBe("48.96");
    expect(formatMark(262.14)).toBe("4:22.14");
    expect(formatMark(578.0)).toBe("9:38.00");
    expect(formatMark(65.05)).toBe("1:05.05");
  });

  it("turns a time over a distance into pace per km and per mile", () => {
    const pace = paceOf(578.1, 3200);
    expect(pace.perKm).toBeCloseTo(180.66, 2);
    expect(pace.perMile).toBeCloseTo(290.74, 2);
  });

  it("gets faster at each high school level of every event", () => {
    // From the region field up to the state champion. The D1 walk-on mark is
    // a coach's floor, so it may sit either side of the champion.
    for (const row of BENCHMARKS) {
      const s = row.seconds;
      expect(s.scorer).toBeLessThan(s.field);
      expect(s.qualifier).toBeLessThan(s.scorer);
      expect(s.champion).toBeLessThan(s.qualifier);
      expect(s.d1).toBeLessThan(s.scorer);
    }
  });
});

describe("road shares", () => {
  it("names the place a share of the field reaches", () => {
    expect(placeFor("top10", 8765)).toBe(877);
    expect(placeFor("half", 29548)).toBe(14774);
    expect(placeFor("top1", 29548)).toBe(296);
    expect(placeFor("top5", 4310)).toBe(216);
    expect(placeFor("top10", 11012)).toBe(1102);
  });

  it("writes a place as an English ordinal", () => {
    expect(ordinal(1)).toBe("1st");
    expect(ordinal(431)).toBe("431st");
    expect(ordinal(1102)).toBe("1,102nd");
    expect(ordinal(2753)).toBe("2,753rd");
    expect(ordinal(2955)).toBe("2,955th");
    expect(ordinal(111)).toBe("111th");
    expect(ordinal(112)).toBe("112th");
    expect(ordinal(113)).toBe("113th");
  });

  it("lists the road races from shortest to longest", () => {
    const meters = ROAD_RACES.map((race) => race.meters);
    expect(meters).toEqual([...meters].sort((a, b) => a - b));
    expect(ROAD_RACES.map((race) => race.event)).toEqual([
      "5 km",
      "10 km",
      "10 mile",
      "Half marathon",
      "Marathon",
    ]);
  });

  it("gets slower down the field in every race", () => {
    for (const race of ROAD_RACES) {
      const s = race.seconds;
      expect(s.top1).toBeLessThan(s.top5);
      expect(s.top5).toBeLessThan(s.top10);
      expect(s.top10).toBeLessThan(s.top25);
      expect(s.top25).toBeLessThan(s.half);
    }
  });
});

describe("BenchmarksCard", () => {
  it("shows the road shares with both paces, and where each came from", () => {
    render(
      <MemoryRouter>
        <BenchmarksCard />
      </MemoryRouter>,
    );
    const road = screen.getByRole("region", { name: "Road times table" });
    within(road).getByRole("columnheader", { name: "Top 10%" });
    // Each row is its own field. The page says so, and points to the
    // calculator for one runner's equivalent at another distance.
    const caveat = screen.getByTestId("road-caveat");
    expect(caveat.textContent).toMatch(
      /compare a time with the others in its own row/,
    );
    expect(
      within(caveat)
        .getByRole("link", { name: "Pace calculator" })
        .getAttribute("href"),
    ).toBe("/?tab=calculators&open=calculator#calculators-calculator");
    const marathon = within(road).getByRole("rowheader", { name: "Marathon" })
      .parentElement as HTMLElement;
    within(marathon).getByText("2:56:53");
    within(marathon).getByText("4:12/km · 6:45/mi");
    screen.getByText(/29,548 men\. Top 10% is the 2,955th man/);
    screen.getByText(/4,310 men\. Top 10% is the 431st man/);
    screen.getByText(/11,012 men\. Top 10% is the 1,102nd man/);
    const fiveK = within(road).getByRole("rowheader", { name: "5 km" })
      .parentElement as HTMLElement;
    within(fiveK).getByText("18:53");
    const tenK = within(road).getByRole("rowheader", { name: "10 km" })
      .parentElement as HTMLElement;
    within(tenK).getByText("46:30");
    const half = within(road).getByRole("rowheader", { name: "Half marathon" })
      .parentElement as HTMLElement;
    within(half).getByText("1:37:55");
    expect(
      screen.getByRole("link", { name: "official placings, men" }),
    ).toHaveProperty(
      "href",
      "https://results2.xacte.com/#/e/2625/placings?cat=10300&sex=0",
    );
    expect(
      screen.getAllByRole("link", { name: "official results" }),
    ).toHaveLength(2);
    expect(
      screen.getByRole("link", { name: "2026 yearbook, men's results" }),
    ).toHaveProperty(
      "href",
      "https://cherryblossom.org/wp-content/uploads/2026/06/CB26_Yearbook_June16Update-Corrected.pdf",
    );
    screen.getByRole("link", { name: "official results, men" });
  });

  it("shows every event at every level, with both paces, and its sources", () => {
    render(
      <MemoryRouter>
        <BenchmarksCard />
      </MemoryRouter>,
    );
    const table = screen.getByRole("region", { name: "Good times table" });
    for (const level of LEVELS) {
      within(table).getByRole("columnheader", { name: level.name });
    }
    const rows = within(table).getAllByRole("row");
    expect(rows).toHaveLength(BENCHMARKS.length + 1);
    const mile = within(table).getByRole("rowheader", { name: "3200 m" })
      .parentElement as HTMLElement;
    within(mile).getByText("9:38.10");
    // The state champion, and Villanova's walk-on mark beside him.
    within(mile).getByText("9:12.21");
    within(mile).getByText("9:05.00");
    within(table).getByRole("columnheader", { name: "State champion" });
    expect(
      within(table).queryByRole("columnheader", { name: "Region champion" }),
    ).toBeNull();
    expect(
      screen.getByRole("link", { name: "2026 MPSSAA state meet results" }),
    ).toHaveProperty(
      "href",
      "https://www.athletic.net/TrackAndField/meet/650219/results",
    );
    expect(
      screen.getByRole("link", {
        name: "Villanova's walk-on and scholarship standards",
      }),
    ).toHaveProperty(
      "href",
      "https://villanova.com/sports/2024/10/11/track-field-walk-on-scholarship-standards.aspx",
    );
    expect(
      screen.getByRole("link", { name: "MPSSAA region results page" }),
    ).toHaveProperty(
      "href",
      "https://www.mpssaa.org/2026/track-and-field/region-track-and-field-meet-results/",
    );
    for (const region of ["West", "North", "South", "East"]) {
      screen.getByRole("link", { name: region });
    }
  });
});
