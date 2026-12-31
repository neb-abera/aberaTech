/**
 * The pace scale: one vertical speed axis, min/km and km/h on the left,
 * min/mile on the right, with fixed reference marks and the owner's own.
 *
 * Everything here is arithmetic on plain numbers, so the drawing in
 * PaceScale.tsx holds no math and these functions carry the tests.
 */

import type {
  EffortInfo,
  FieldTest,
  TrainingPace,
} from "../../fitness/core/api";

/** Meters in a statute mile. */
export const MILE_M = 1609.344;

/** km/h for a pace in seconds per km. */
export const kmhFromSecPerKm = (secPerKm: number): number => 3600 / secPerKm;

/** Seconds per km for a speed in km/h. */
export const secPerKmFromKmh = (kmh: number): number => 3600 / kmh;

/** Seconds per mile for a pace in seconds per km. */
export const secPerMileFromSecPerKm = (secPerKm: number): number =>
  (secPerKm * MILE_M) / 1000;

/** A duration as m:ss, rounded to the second. */
export function clock(seconds: number): string {
  const whole = Math.round(seconds);
  const minutes = Math.floor(whole / 60);
  return `${minutes}:${String(whole % 60).padStart(2, "0")}`;
}

/** "4:09 /km · 6:40 /mi" for a speed in km/h. */
export function paces(kmh: number): string {
  const perKm = secPerKmFromKmh(kmh);
  return `${clock(perKm)} /km · ${clock(secPerMileFromSecPerKm(perKm))} /mi`;
}

/** km/h to one decimal, without a trailing .0 on a whole number. */
export function speedLabel(kmh: number): string {
  const rounded = Math.round(kmh * 10) / 10;
  return Number.isInteger(rounded) ? String(rounded) : rounded.toFixed(1);
}

/**
 * The vertical geometry. The running range is linear in speed. Car speeds
 * sit above a break, on a section squeezed so 100 km/h fits the page.
 */
export const geometry = {
  /** Top of the car section, in SVG units. */
  top: 44,
  /** Fastest speed drawn, km/h. */
  carTop: 100,
  /** Slowest speed of the car section, km/h. */
  carBottom: 40,
  carHeight: 175,
  gap: 22,
  /** Fastest speed on the running section, km/h. */
  runTop: 38.5,
  /** Slowest speed drawn: 12:00 /km is 5 km/h. */
  runBottom: 4.6,
  /** Bottom of the running section, in SVG units. */
  bottom: 820,
} as const;

const runTopY = geometry.top + geometry.carHeight + geometry.gap;
const runScale =
  (geometry.bottom - runTopY) / (geometry.runTop - geometry.runBottom);
const carScale = geometry.carHeight / (geometry.carTop - geometry.carBottom);

/** The y of a speed in km/h. Faster is higher. */
export function y(kmh: number): number {
  if (kmh > geometry.runTop)
    return geometry.top + (geometry.carTop - kmh) * carScale;
  return runTopY + (geometry.runTop - kmh) * runScale;
}

/** Where the running section starts, for the ruler. */
export const runSectionTop = runTopY;

/**
 * Move label positions apart, keeping order, so no two sit closer than
 * `gap`. Pushes down first, then back up if the last one passes `max`.
 * No label rises above `min`: when the stack is too tall for both, it
 * runs past `max`.
 */
export function spread(
  targets: number[],
  gap: number,
  max = Number.POSITIVE_INFINITY,
  min = Number.NEGATIVE_INFINITY,
): number[] {
  const out: number[] = [];
  for (const target of targets) {
    const previous = out.length > 0 ? out[out.length - 1] : undefined;
    out.push(
      previous === undefined ? target : Math.max(target, previous + gap),
    );
  }
  for (let i = out.length - 1; i >= 0; i--) {
    const limit = i === out.length - 1 ? max : out[i + 1] - gap;
    if (out[i] > limit) out[i] = limit;
  }
  for (let i = 0; i < out.length; i++) {
    const limit = i === 0 ? min : out[i - 1] + gap;
    if (out[i] < limit) out[i] = limit;
  }
  return out;
}

/** A tick on the min/km side: a round pace, bold when it is an anchor. */
export interface KmTick {
  secPerKm: number;
  anchor: boolean;
}

/**
 * min/km ticks. The anchors are the four to memorize, 20, 15, 12 and 10
 * km/h, and 2:00 for 30 km/h. 8:00 is left out: it sat under the line of
 * an aerobic threshold test at 7.2 km/h on the sheet this page came from.
 */
export const kmTicks: KmTick[] = [
  100, 120, 140, 150, 180, 210, 240, 300, 360, 420, 600, 720,
].map((secPerKm) => ({
  secPerKm,
  anchor: [120, 180, 240, 300, 360].includes(secPerKm),
}));

/** min/mile ticks, in seconds per mile. */
export const mileTicks: number[] = [
  165, 180, 210, 240, 270, 300, 360, 420, 480, 600, 720, 900, 1080,
];

/** A reference mark: a world record or a car speed. */
export interface Mark {
  kmh: number;
  title: string;
  detail: string;
}

const raceKmh = (meters: number, seconds: number) => (meters / seconds) * 3.6;

/**
 * Men's world records as of the 2026 revision. The distance marks match
 * HumanLimits.cs on the server, which the fitness model scores against.
 * 100 m and 200 m share one mark: 37.6 and 37.5 km/h are one point here.
 */
export const records: Mark[] = [
  {
    kmh: (raceKmh(100, 9.58) + raceKmh(200, 19.19)) / 2,
    title: "100 m and 200 m · 9.58 and 19.19 Bolt",
    detail: "",
  },
  { kmh: raceKmh(400, 43.03), title: "400 m · 43.03 van Niekerk", detail: "" },
  { kmh: raceKmh(800, 100.91), title: "800 m · 1:40.91 Rudisha", detail: "" },
  {
    kmh: raceKmh(MILE_M, 223.13),
    title: "Mile · 3:43.13 El Guerrouj",
    detail: "",
  },
  {
    kmh: raceKmh(5000, 755.36),
    title: "5,000 m · 12:35.36 Cheptegei",
    detail: "",
  },
  {
    kmh: raceKmh(10_000, 1571),
    title: "10,000 m · 26:11.00 Cheptegei",
    detail: "",
  },
  {
    kmh: raceKmh(21_097.5, 3402),
    title: "Half marathon · 56:42 Kiplimo",
    detail: "",
  },
  {
    kmh: raceKmh(42_195, 7235),
    title: "Marathon · 2:00:35 Kiptum",
    detail: "",
  },
].map((mark) => ({ ...mark, detail: paces(mark.kmh) }));

/** Bolt's measured peak in the 2009 100 m final, 12.42 m/s. */
export const boltPeak: Mark = {
  kmh: 12.42 * 3.6,
  title: "Bolt's top speed, 100 m, 2009",
  detail: paces(12.42 * 3.6),
};

/** A car speed, metric on the left and its imperial equivalent on the right. */
export interface CarMark {
  kmh: number;
  name: string;
}

export const cars: CarMark[] = [
  { kmh: 100, name: "Highway" },
  { kmh: 70, name: "Main road" },
  { kmh: 40, name: "Neighborhood street" },
];

/** mph for a speed in km/h. */
export const mph = (kmh: number): number => (kmh * 1000) / MILE_M;

/** Typical gym treadmill top speed, km/h. */
export const treadmillBand = { from: 20, to: 25 } as const;

/** One of the owner's marks: a point, or a range for a training zone. */
export interface OwnMark {
  /** The faster end, km/h. */
  kmh: number;
  /** The slower end of a range, km/h. Absent for a point. */
  slowKmh?: number;
  title: string;
  detail: string;
}

const dayLabel = (iso: string) =>
  new Date(`${iso.slice(0, 10)}T12:00:00Z`).toLocaleDateString("en-US", {
    day: "numeric",
    month: "short",
    year: "numeric",
    timeZone: "UTC",
  });

/**
 * An effort's name without its notes in brackets, such as "(watch GPS
 * read 4.91 mi)". The note pushed the label past the scale's left edge.
 */
const shortName = (name: string) => name.replace(/\s*\([^)]*\)/g, "").trim();

/**
 * The owner's marks from the fitness console's own data: the newest
 * aerobic threshold test, the three newest races and AFT 2-miles, the
 * training pace zones the console derives from his fitness, and the lactate
 * threshold pace he logged. Nothing here is a reading of a training run as
 * a test.
 */
export function ownMarks(input: {
  fieldTests: FieldTest[];
  efforts: EffortInfo[];
  trainingPaces: TrainingPace[];
  /** His logged lactate threshold pace, when he has one. */
  ltSecPerKm?: number | null;
}): OwnMark[] {
  const marks: OwnMark[] = [];

  for (const zone of input.trainingPaces) {
    const fast = kmhFromSecPerKm(zone.fastSecPerKm);
    const slow = kmhFromSecPerKm(zone.slowSecPerKm);
    marks.push({
      kmh: fast,
      slowKmh: slow,
      title: `${zone.name} pace`,
      detail: `${clock(zone.slowSecPerKm)} to ${clock(zone.fastSecPerKm)} /km · ${clock(
        secPerMileFromSecPerKm(zone.slowSecPerKm),
      )} to ${clock(secPerMileFromSecPerKm(zone.fastSecPerKm))} /mi`,
    });
  }

  if (input.ltSecPerKm != null) {
    const kmh = kmhFromSecPerKm(input.ltSecPerKm);
    marks.push({ kmh, title: "Lactate threshold pace", detail: paces(kmh) });
  }

  const aet = input.fieldTests
    .filter((test) => test.kind === "aet")
    .sort((a, b) => b.date.localeCompare(a.date))[0];
  if (aet) {
    const kmh = kmhFromSecPerKm(aet.secPerKm);
    marks.push({
      kmh,
      title: `Aerobic threshold, ${dayLabel(aet.date)}`,
      detail: `${paces(kmh)} · ${Math.round(aet.averageHr)} bpm`,
    });
  }

  const newest = [...input.efforts]
    .sort((a, b) => b.date.localeCompare(a.date))
    .slice(0, 3);
  for (const effort of newest) {
    const kmh = raceKmh(effort.distanceMeters, effort.seconds);
    marks.push({
      kmh,
      title: `${shortName(effort.name)}, ${dayLabel(effort.date)}`,
      detail: paces(kmh),
    });
  }

  return marks.sort((a, b) => midpoint(b) - midpoint(a));
}

/** The y a mark's label points at: a point, or the middle of a range. */
export const midpoint = (mark: OwnMark): number =>
  mark.slowKmh === undefined ? mark.kmh : (mark.kmh + mark.slowKmh) / 2;

/** The least distance between two labels on one side, in SVG units. */
export const LABEL_GAP = 34;

/** The y of the treadmill band's label, the middle of the band. */
export const treadmillLabelY =
  (y(treadmillBand.to) + y(treadmillBand.from)) / 2;

/**
 * Where the owner's labels sit, top to bottom, for marks sorted fastest
 * first. They are spread apart and end at the foot of the scale. The top
 * one stays under the treadmill band's label, which shares their side: a
 * stack of nine or more runs past the foot instead, and the frame grows
 * to hold it.
 */
export function ownLabelYs(marks: OwnMark[]): number[] {
  return spread(
    marks.map((mark) => y(midpoint(mark))),
    LABEL_GAP,
    geometry.bottom - 8,
    treadmillLabelY + 32,
  );
}
