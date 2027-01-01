/**
 * The pace scale: one vertical speed axis, min/km and km/h left of the rail,
 * min/mile right of it, then one column of labels for the fixed reference
 * marks and the owner's own.
 *
 * Everything here is arithmetic on plain numbers, so the drawing in
 * PaceScale.tsx holds no math and these functions carry the tests.
 */

import type {
  EffortInfo,
  FieldTest,
  TrainingPace,
} from "../../fitness/core/api";
import { bandEnds } from "../../fitness/core/paceRows";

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
 * The vertical axis. The running range is linear in speed. Car speeds sit
 * above a break, on a section squeezed so 100 km/h fits the page. The two
 * heights are the least each section takes: a section grows until every
 * label beside it has room.
 */
export const geometry = {
  /** Top of the car section, in px. */
  top: 44,
  /** Fastest speed drawn, km/h. */
  carTop: 100,
  /** Slowest speed of the car section, km/h. */
  carBottom: 40,
  carHeight: 175,
  /** The break between the two sections. */
  gap: 22,
  /** Fastest speed on the running section, km/h. */
  runTop: 38.5,
  /** Slowest speed drawn: 12:00 /km is 5 km/h. */
  runBottom: 4.6,
  runHeight: 579,
  /** Room under the running section. */
  foot: 24,
} as const;

/** The axis of one drawing: where each section sits, and the y of a speed. */
export interface Axis {
  /** Where the running section starts. */
  runTop: number;
  /** Bottom of the running section. */
  bottom: number;
  /** The y of a speed in km/h. Faster is higher. */
  y: (kmh: number) => number;
}

export function axis(
  carHeight: number = geometry.carHeight,
  runHeight: number = geometry.runHeight,
): Axis {
  const runTop = geometry.top + carHeight + geometry.gap;
  const carScale = carHeight / (geometry.carTop - geometry.carBottom);
  const runScale = runHeight / (geometry.runTop - geometry.runBottom);
  return {
    runTop,
    bottom: runTop + runHeight,
    y: (kmh) =>
      kmh > geometry.runTop
        ? geometry.top + (geometry.carTop - kmh) * carScale
        : runTop + (geometry.runTop - kmh) * runScale,
  };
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

/** A car speed. Its label gives km/h, then mph. */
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
 * read 4.91 mi)". The note says how the effort was measured, which the
 * scale does not draw.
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
    // The faster end first, in the order the Training tab prints a band.
    const [first, second] = bandEnds(zone);
    marks.push({
      kmh: fast,
      slowKmh: slow,
      title: `${zone.name} pace`,
      detail: `${clock(first)} to ${clock(second)} /km · ${clock(
        secPerMileFromSecPerKm(first),
      )} to ${clock(secPerMileFromSecPerKm(second))} /mi`,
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

/** What a mark is. The drawing gives each kind its own color. */
export type MarkKind = "car" | "record" | "treadmill" | "own";

/** One mark on the scale: a point, or a range between two speeds. */
export interface ScaleMark extends OwnMark {
  kind: MarkKind;
}

/**
 * Every mark the scale draws, fastest first: the car speeds, Bolt's peak,
 * the records, the treadmill band, and the owner's own. One list, so a
 * phone and a desktop draw the same marks in the same order.
 */
export function scaleMarks(own: OwnMark[]): ScaleMark[] {
  const marks: ScaleMark[] = [
    ...cars.map((car) => ({
      kind: "car" as const,
      kmh: car.kmh,
      title: `${car.name} · ${car.kmh} km/h`,
      detail: `${Math.round(mph(car.kmh))} mph · ${paces(car.kmh)}`,
    })),
    { kind: "record", ...boltPeak },
    ...records.map((record) => ({ kind: "record" as const, ...record })),
    {
      kind: "treadmill",
      kmh: treadmillBand.to,
      slowKmh: treadmillBand.from,
      title: "Gym treadmill top speed",
      detail: `${treadmillBand.from} to ${treadmillBand.to} km/h`,
    },
    ...own.map((mark) => ({ kind: "own" as const, ...mark })),
  ];
  return marks.sort((a, b) => midpoint(b) - midpoint(a));
}

/**
 * Columns, in px from the left edge: km/h, min/km, the rail, min/mile, then
 * the labels. The first four take 150 px, so a 320 px screen keeps a label
 * column.
 */
export const columns = {
  /** Right edge of the km/h numbers. */
  kmh: 25,
  /** Right edge of the min/km numbers. */
  minKm: 64,
  /** Left edge of the rail. */
  rail: 73,
  railWidth: 16,
  /** Left edge of the min/mile numbers. */
  mile: 98,
  /** Left edge of the labels. */
  label: 150,
} as const;

/** A label's two kinds of line: font size, weight, and line height in px. */
export const labelText = {
  title: { size: 12.5, weight: 700, line: 15 },
  detail: { size: 11, weight: 400, line: 13.5 },
} as const;

/** The least room between two labels, in px. */
export const LABEL_GAP = 9;

/** The width of words drawn at a size and weight, in px. */
export type Measure = (text: string, size: number, weight: number) => number;

/** A date as dayLabel writes it, such as "Dec 5, 2026". */
const DATE = /\b[A-Z][a-z]{2} \d{1,2}, \d{4}\b/g;
/** Stands in for the spaces inside a date while the words are divided. */
const HELD = "\u00a0";

/**
 * Break words into lines no wider than `width`. A line breaks at " · "
 * first, then at a space. One word wider than the column keeps its line,
 * and a date stays whole: its three words count as one.
 */
export function wrap(
  text: string,
  width: number,
  measure: (text: string) => number,
): string[] {
  if (text === "") return [];
  const plain = (words: string) => words.split(HELD).join(" ");
  const wide = (words: string) => measure(plain(words));
  const lines: string[] = [];
  const held = text.replace(DATE, (date) => date.split(" ").join(HELD));
  for (const part of held.split(" · ")) {
    const last = lines[lines.length - 1];
    if (last !== undefined && wide(`${last} · ${part}`) <= width) {
      lines[lines.length - 1] = `${last} · ${part}`;
      continue;
    }
    let line = "";
    for (const word of part.split(" ")) {
      const next = line === "" ? word : `${line} ${word}`;
      if (line !== "" && wide(next) > width) {
        lines.push(line);
        line = word;
      } else {
        line = next;
      }
    }
    lines.push(line);
  }
  return lines.map(plain);
}

/** A mark with its label broken into lines and given a place. */
export interface PlacedMark extends ScaleMark {
  titleLines: string[];
  detailLines: string[];
  /** The y on the rail the label points at. */
  y: number;
  /** Top of the label. */
  top: number;
  /** Height of the label. */
  height: number;
}

/** One drawing of the scale, for one width. */
export interface ScaleLayout {
  width: number;
  height: number;
  /** The widest a label's line may be. */
  labelWidth: number;
  axis: Axis;
  marks: PlacedMark[];
}

/**
 * Lay the scale out for a width. A narrow column wraps its labels onto more
 * lines, and each section of the axis grows until its labels fit beside it.
 * Each label sits level with its mark, and moves down, then back up, where
 * marks crowd.
 */
export function layout(
  marks: ScaleMark[],
  width: number,
  measure: Measure,
): ScaleLayout {
  // Four px spare: a browser draws a line a little wider than it measures.
  const labelWidth = Math.max(80, width - columns.label - 4);
  const { title, detail } = labelText;
  const sized = marks.map((mark) => {
    const titleLines = wrap(mark.title, labelWidth, (text) =>
      measure(text, title.size, title.weight),
    );
    const detailLines = wrap(mark.detail, labelWidth, (text) =>
      measure(text, detail.size, detail.weight),
    );
    const height =
      titleLines.length * title.line + detailLines.length * detail.line + 1;
    return { ...mark, titleLines, detailLines, height };
  });

  const need = (car: boolean) =>
    sized
      .filter((mark) => midpoint(mark) > geometry.runTop === car)
      .reduce((sum, mark) => sum + mark.height + LABEL_GAP, 0);
  const scale = axis(
    Math.max(geometry.carHeight, Math.ceil(need(true))),
    Math.max(geometry.runHeight, Math.ceil(need(false)) + 12),
  );
  const height = scale.bottom + geometry.foot;

  const placed: PlacedMark[] = [];
  let floor = geometry.top - 14;
  for (const mark of sized) {
    const y = scale.y(midpoint(mark));
    const top = Math.max(y - mark.height / 2, floor);
    placed.push({ ...mark, y, top });
    floor = top + mark.height + LABEL_GAP;
  }
  let ceiling = height - 4;
  for (let i = placed.length - 1; i >= 0; i--) {
    const mark = placed[i];
    if (mark.top + mark.height > ceiling) mark.top = ceiling - mark.height;
    ceiling = mark.top - LABEL_GAP;
  }

  return { width, height, labelWidth, axis: scale, marks: placed };
}
