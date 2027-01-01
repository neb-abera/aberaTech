import { describe, expect, it } from "vitest";
import {
  axis,
  clock,
  columns,
  geometry,
  kmhFromSecPerKm,
  LABEL_GAP,
  labelText,
  layout,
  type Measure,
  midpoint,
  mph,
  type OwnMark,
  ownMarks,
  paces,
  records,
  scaleMarks,
  secPerMileFromSecPerKm,
  speedLabel,
  wrap,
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
    const { y, bottom } = axis();
    expect(y(100)).toBe(geometry.top);
    expect(y(60)).toBeLessThan(y(40));
    expect(y(40)).toBeLessThan(y(38.5));
    expect(y(20)).toBeLessThan(y(10));
    expect(y(geometry.runBottom)).toBeCloseTo(bottom, 6);
  });

  it("keeps 100 km/h at the top when a section grows", () => {
    const short = axis();
    const tall = axis(300, 900);
    expect(tall.y(100)).toBe(geometry.top);
    expect(tall.runTop - short.runTop).toBe(300 - geometry.carHeight);
    expect(tall.y(geometry.runBottom)).toBeCloseTo(tall.bottom, 6);
    expect(tall.bottom - tall.runTop).toBe(900);
  });

  it("holds the half marathon record to Kiplimo's 56:42, as the server does", () => {
    const half = records.find((r) => r.title.startsWith("Half marathon"));
    expect(half?.title).toBe("Half marathon · 56:42 Kiplimo");
    expect(half?.detail).toBe("2:41 /km · 4:20 /mi");
  });
});

/** A stand-in for the browser: every letter is 0.55 of its size, bold 0.6. */
const measure: Measure = (text, size, weight) =>
  text.length * size * (weight >= 700 ? 0.6 : 0.55);
const letters = (text: string) => text.length * 10;

describe("wrap", () => {
  it("leaves words that fit on one line", () => {
    expect(wrap("Mile · 3:43.13 El Guerrouj", 300, letters)).toEqual([
      "Mile · 3:43.13 El Guerrouj",
    ]);
  });

  it("breaks at the dot before it breaks at a space", () => {
    expect(wrap("Half marathon · 56:42 Kiplimo", 200, letters)).toEqual([
      "Half marathon",
      "56:42 Kiplimo",
    ]);
  });

  it("breaks at spaces when one part is still too wide", () => {
    expect(
      wrap("5 mile time trial, Hinds Point certified course", 200, letters),
    ).toEqual(["5 mile time trial,", "Hinds Point", "certified course"]);
  });

  it("keeps a word wider than the column on its own line", () => {
    expect(wrap("a Llanfairpwllgwyngyll b", 100, letters)).toEqual([
      "a",
      "Llanfairpwllgwyngyll",
      "b",
    ]);
  });

  it("draws no line for no words", () => {
    expect(wrap("", 100, letters)).toEqual([]);
  });

  // On 2026-12-31 his iPhone split two dates. One label ended a line with
  // "Dec" and began the next with the day. Another left the year alone.
  it("keeps a date whole when its line breaks", () => {
    expect(wrap("Aerobic threshold, May 9, 2026", 240, letters)).toEqual([
      "Aerobic threshold,",
      "May 9, 2026",
    ]);
    expect(
      wrap(
        "5 mile time trial, Hinds Point certified course, Dec 5, 2026",
        280,
        letters,
      ),
    ).toEqual([
      "5 mile time trial, Hinds",
      "Point certified course,",
      "Dec 5, 2026",
    ]);
  });

  it("gives back plain spaces inside a date", () => {
    expect(wrap("Run, Dec 13, 2026", 300, letters)).toEqual([
      "Run, Dec 13, 2026",
    ]);
  });
});

/** Ten marks shaped like his: six paces, two thresholds, two efforts. */
const ten: OwnMark[] = [
  { kmh: 21.2, title: "Fast reps pace", detail: "2:50 /km · 4:33 /mi" },
  { kmh: 12, title: "5 km race, Dec 5, 2026", detail: "5:00 /km · 8:03 /mi" },
  {
    kmh: 11.8,
    title: "5 mile time trial, Hinds Point certified course, Nov 5, 2026",
    detail: "5:05 /km · 8:11 /mi",
  },
  { kmh: 11.4, title: "Rep pace", detail: "5:16 /km · 8:28 /mi" },
  { kmh: 11, title: "Interval pace", detail: "5:27 /km · 8:47 /mi" },
  {
    kmh: 10.6,
    title: "Lactate threshold pace",
    detail: "5:40 /km · 9:07 /mi",
  },
  { kmh: 10.4, title: "Threshold pace", detail: "5:46 /km · 9:17 /mi" },
  { kmh: 9.6, title: "Marathon pace", detail: "6:15 /km · 10:03 /mi" },
  {
    kmh: 9.1,
    slowKmh: 8,
    title: "Easy pace",
    detail: "6:36 to 7:30 /km · 10:37 to 12:04 /mi",
  },
  {
    kmh: 8.3,
    title: "Aerobic threshold test, May 9, 2026",
    detail: "7:14 /km · 11:38 /mi at 146 bpm",
  },
];

describe("scaleMarks", () => {
  it("draws 13 marks before any of his own, fastest first", () => {
    const marks = scaleMarks([]);
    // Bolt's peak, 44.7 km/h, sits between the two slower road speeds.
    // The treadmill band's middle, 22.5 km/h, sits under the 10,000 m.
    expect(marks.map((mark) => mark.kind)).toEqual([
      "car",
      "car",
      "record",
      "car",
      ...Array.from({ length: 6 }, () => "record"),
      "treadmill",
      "record",
      "record",
    ]);
    expect(marks[0].title).toBe("Highway · 100 km/h");
    expect(marks[0].detail).toBe("62 mph · 0:36 /km · 0:58 /mi");
  });

  it("puts his marks in the same list, by speed", () => {
    const marks = scaleMarks(ten);
    expect(marks).toHaveLength(23);
    const speeds = marks.map(midpoint);
    expect(speeds).toEqual([...speeds].sort((a, b) => b - a));
    expect(marks.filter((mark) => mark.kind === "own")).toHaveLength(10);
  });

  it("draws the treadmill as the band from 20 to 25 km/h", () => {
    const treadmill = scaleMarks([]).find((mark) => mark.kind === "treadmill");
    expect(treadmill).toMatchObject({
      kmh: 25,
      slowKmh: 20,
      title: "Gym treadmill top speed",
      detail: "20 to 25 km/h",
    });
  });
});

describe("layout", () => {
  /** A 393 px phone leaves the card 319 px. A desktop caps at 560. */
  const widths = [319, 360, 560];
  const marks = scaleMarks(ten);

  it("draws the same marks in the same order at every width", () => {
    const titles = widths.map((width) =>
      layout(marks, width, measure).marks.map((mark) => mark.title),
    );
    expect(titles[0]).toEqual(marks.map((mark) => mark.title));
    expect(titles[1]).toEqual(titles[0]);
    expect(titles[2]).toEqual(titles[0]);
  });

  it("keeps every line of every label inside the label column", () => {
    for (const width of widths) {
      const plan = layout(marks, width, measure);
      expect(plan.labelWidth).toBeLessThanOrEqual(width - columns.label);
      for (const mark of plan.marks) {
        for (const line of mark.titleLines)
          expect(
            measure(line, labelText.title.size, labelText.title.weight),
          ).toBeLessThanOrEqual(plan.labelWidth);
        for (const line of mark.detailLines)
          expect(
            measure(line, labelText.detail.size, labelText.detail.weight),
          ).toBeLessThanOrEqual(plan.labelWidth);
      }
    }
  });

  it("keeps the labels in order, a gap apart, and on the drawing", () => {
    for (const width of widths) {
      const plan = layout(marks, width, measure);
      expect(plan.marks[0].top).toBeGreaterThanOrEqual(0);
      for (let i = 1; i < plan.marks.length; i++) {
        const above = plan.marks[i - 1];
        expect(plan.marks[i].top - (above.top + above.height)).toBeGreaterThan(
          LABEL_GAP - 0.001,
        );
      }
      const last = plan.marks[plan.marks.length - 1];
      expect(last.top + last.height).toBeLessThanOrEqual(plan.height);
    }
  });

  it("wraps more and grows taller on a narrower column", () => {
    const lines = (width: number) =>
      layout(marks, width, measure).marks.reduce(
        (sum, mark) => sum + mark.titleLines.length + mark.detailLines.length,
        0,
      );
    expect(lines(319)).toBeGreaterThan(lines(560));
    expect(layout(marks, 319, measure).height).toBeGreaterThan(
      layout(marks, 560, measure).height,
    );
  });

  it("points each label at its mark's place on the rail", () => {
    const plan = layout(marks, 319, measure);
    for (const mark of plan.marks)
      expect(mark.y).toBeCloseTo(plan.axis.y(midpoint(mark)), 6);
  });

  it("keeps the two sections at their least height when the labels fit", () => {
    const plan = layout(scaleMarks([]), 560, measure);
    expect(plan.axis.runTop).toBe(
      geometry.top + geometry.carHeight + geometry.gap,
    );
    expect(plan.axis.bottom - plan.axis.runTop).toBe(geometry.runHeight);
    expect(plan.height).toBe(plan.axis.bottom + geometry.foot);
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
          date: "2026-04-17",
          name: "AFT 2-mile (watch GPS read 2.01 mi)",
          distanceMeters: 2 * 1609.344,
          seconds: 989,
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
      "AFT 2-mile, Apr 17, 2026",
      "Easy pace",
      "Aerobic threshold, Nov 23, 2026",
    ]);
    // 989 s over 2 miles is 494.5 s a mile, which rounds up.
    expect(marks[0].detail).toBe("5:07 /km · 8:15 /mi");
    // A band reads faster end first, as the Training tab prints it.
    expect(marks[1].detail).toBe("6:00 to 6:40 /km · 9:39 to 10:44 /mi");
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
