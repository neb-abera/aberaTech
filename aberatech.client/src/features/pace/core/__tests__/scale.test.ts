import { describe, expect, it } from "vitest";
import {
  clock,
  geometry,
  kmhFromSecPerKm,
  LABEL_GAP,
  mph,
  ownLabelYs,
  ownMarks,
  paces,
  records,
  secPerMileFromSecPerKm,
  speedLabel,
  spread,
  treadmillLabelY,
  y,
} from "../scale";

describe("conversions", () => {
  it("turns km/h into the paces a runner reads", () => {
    expect(paces(12)).toBe("5:00 /km · 8:03 /mi");
    expect(paces(15)).toBe("4:00 /km · 6:26 /mi");
    expect(clock(secPerMileFromSecPerKm(240))).toBe("6:26");
    expect(kmhFromSecPerKm(180)).toBe(20);
  });

  it("puts 60 mph at a minute a mile and 100 km/h at 62 mph", () => {
    expect(clock(secPerMileFromSecPerKm(3600 / (60 * 1.609344)))).toBe("1:00");
    expect(Math.round(mph(100))).toBe(62);
  });

  it("drops a trailing .0 from a whole speed", () => {
    expect(speedLabel(20)).toBe("20");
    expect(speedLabel(3600 / 140)).toBe("25.7");
  });
});

describe("the axis", () => {
  it("draws faster higher, across the break", () => {
    expect(y(100)).toBe(geometry.top);
    expect(y(60)).toBeLessThan(y(40));
    expect(y(40)).toBeLessThan(y(38.5));
    expect(y(20)).toBeLessThan(y(10));
    expect(y(geometry.runBottom)).toBeCloseTo(geometry.bottom, 6);
  });

  it("holds the half marathon record to Kiplimo's 56:42, as the server does", () => {
    const half = records.find((r) => r.title.startsWith("Half marathon"));
    expect(half?.title).toBe("Half marathon · 56:42 Kiplimo");
    expect(half?.detail).toBe("2:41 /km · 4:20 /mi");
  });
});

describe("spread", () => {
  it("keeps labels at least the gap apart, in order", () => {
    expect(spread([100, 110, 115, 300], 34)).toEqual([100, 134, 168, 300]);
  });

  it("pulls the last labels back up when they would run off the bottom", () => {
    expect(spread([100, 110], 34, 120)).toEqual([86, 120]);
  });

  it("runs past the bottom when the top label would rise above the floor", () => {
    expect(spread([100, 110], 34, 120, 90)).toEqual([90, 124]);
    expect(spread([100, 110], 34, 200, 90)).toEqual([100, 134]);
  });
});

describe("ownLabelYs", () => {
  const stack = (count: number) =>
    // Paces from 4:30 to 7:30 /km, fastest first, as his marks are.
    ownLabelYs(
      Array.from({ length: count }, (_, i) => ({
        kmh: kmhFromSecPerKm(270 + (180 * i) / (count - 1)),
        title: `Mark ${i}`,
        detail: "",
      })),
    );

  it("keeps eight marks on the scale, the last at its foot", () => {
    const ys = stack(8);
    expect(ys[7]).toBe(geometry.bottom - 8);
    expect(ys[0]).toBe(geometry.bottom - 8 - 7 * LABEL_GAP);
  });

  it("keeps the top label clear of the treadmill band's label", () => {
    // Ten marks, with Mod and the LT pace, reached the treadmill label and
    // the top leader ran through its letters. The treadmill label's two
    // lines end 15 units under its y, and a mark's title starts 13 above
    // its own.
    for (const count of [9, 10, 11, 12]) {
      const ys = stack(count);
      expect(ys[0]).toBeGreaterThanOrEqual(treadmillLabelY + 28);
      for (let i = 1; i < ys.length; i++)
        expect(ys[i] - ys[i - 1]).toBeGreaterThanOrEqual(LABEL_GAP);
    }
  });
});

describe("ownMarks", () => {
  it("draws the newest aerobic test, the newest efforts and the zones, fastest first", () => {
    const marks = ownMarks({
      fieldTests: [
        {
          kind: "aet",
          activityId: "a",
          date: "2026-10-01",
          secPerKm: 520,
          averageHr: 150,
          driftPercent: 3,
          indoor: true,
          evidence: "",
        },
        {
          kind: "aet",
          activityId: "b",
          date: "2026-11-23",
          secPerKm: 497,
          averageHr: 158.5,
          driftPercent: 1.2,
          indoor: true,
          evidence: "",
        },
      ],
      efforts: [
        {
          id: null,
          kind: "Aft2Mile",
          date: "2026-04-03",
          name: "AFT 2-mile (watch GPS read 2.01 mi)",
          distanceMeters: 2 * 1609.344,
          seconds: 1009,
          altitudeMeters: 1200,
          vdot: 40,
          isAnchor: true,
          removable: false,
          note: null,
        },
      ],
      trainingPaces: [
        {
          zone: "E",
          name: "Easy",
          purpose: "",
          fastSecPerKm: 360,
          slowSecPerKm: 400,
          kmhLow: 8.6,
          kmhHigh: 9.6,
        },
      ],
    });

    expect(marks.map((m) => m.title)).toEqual([
      "AFT 2-mile, Apr 3, 2026",
      "Easy pace",
      "Aerobic threshold, Nov 23, 2026",
    ]);
    // 1009 s over 2 miles is 504.5 s a mile, which rounds up.
    expect(marks[0].detail).toBe("5:13 /km · 8:25 /mi");
    expect(marks[1].detail).toBe("6:40 to 6:00 /km · 10:44 to 9:39 /mi");
    expect(marks[2].detail).toBe("8:17 /km · 13:20 /mi · 159 bpm");
  });

  it("draws his logged lactate threshold pace as a point", () => {
    // Neb, 2026-12-31: "add my lactate threshold pace also".
    const marks = ownMarks({
      fieldTests: [],
      efforts: [],
      trainingPaces: [],
      ltSecPerKm: 340,
    });
    expect(marks).toHaveLength(1);
    expect(marks[0].title).toBe("Lactate threshold pace");
    expect(marks[0].detail).toBe("5:40 /km · 9:07 /mi");
    expect(marks[0].slowKmh).toBeUndefined();
    expect(marks[0].kmh).toBeCloseTo(3600 / 340, 6);
  });

  it("draws nothing when the console has nothing", () => {
    expect(
      ownMarks({ fieldTests: [], efforts: [], trainingPaces: [] }),
    ).toEqual([]);
  });
});
