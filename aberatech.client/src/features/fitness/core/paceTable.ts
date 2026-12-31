import type { Equivalents } from "./calculator";

export const MILE_METERS = 1609.344;

/**
 * The rows of the pace table, shortest first. Every input shows all of
 * them. The server's equivalents (Domain/PaceCalculator.cs) cover each one
 * from 400 m. Its formula does not reach the 100 m and 200 m rows.
 */
export const PACE_DISTANCES: readonly { label: string; meters: number }[] = [
  { label: "100 m", meters: 100 },
  { label: "200 m", meters: 200 },
  { label: "400 m", meters: 400 },
  { label: "800 m", meters: 800 },
  { label: "1 km", meters: 1000 },
  { label: "1,200 m", meters: 1200 },
  { label: "1,500 m", meters: 1500 },
  { label: "1,600 m", meters: 1600 },
  { label: "1 mile", meters: MILE_METERS },
  { label: "2 km", meters: 2000 },
  { label: "3,200 m", meters: 3200 },
  { label: "2 mile", meters: 2 * MILE_METERS },
  { label: "5 km", meters: 5000 },
  { label: "5 mile", meters: 5 * MILE_METERS },
  { label: "10 km", meters: 10000 },
  { label: "10 mile", meters: 10 * MILE_METERS },
  { label: "Half marathon", meters: 21097.5 },
  { label: "Marathon", meters: 42195 },
];

/**
 * The columns of the pace table, in order. Every input shows all of them,
 * and "Per mile" only when its switch is on.
 * A cell with no value shows a dash. The test file fails if a second set
 * of headings appears.
 */
export const PACE_COLUMNS = [
  "Distance",
  "Split in race",
  "Race, Daniels",
  "Per km",
  "Per mile",
  "Race, Riegel",
  "Race now",
  "Gap",
] as const;

/**
 * A cell's seconds. Null: this input gives the cell no value. Undefined:
 * the server has not answered yet.
 */
export type Cell = number | null | undefined;

/** One distance across every column. The table's only row type. */
export interface PaceRow {
  label: string;
  meters: number;
  /** Under 1,500 m, where neither model was built to reach. */
  extrapolated: boolean;
  /** This distance as a piece of the race entered, at its even pace. */
  evenSplit: Cell;
  /** A whole race at this distance, at the fitness the table is for. */
  whole: Cell;
  /** Whole race ÷ distance, per km and per mile. */
  perKm: Cell;
  perMile: Cell;
  /** The VDOT on file, beside a race entered. */
  now: Cell;
  /** Riegel's scaling of the race entered. */
  riegel: Cell;
}

/** A race typed or picked: its distance and time. */
export interface RaceInput {
  label: string;
  meters: number;
  seconds: number;
}

/**
 * The pace table for any input, from one function. `race` is the race
 * entered (typed, a goal, or a goal chip), or null for the VDOT on file.
 * `equivalents` and `now` are the server's answers for that input: null
 * while it calculates, and `now` null when no race was entered.
 */
export function buildPaceTable(input: {
  race: RaceInput | null;
  equivalents: Equivalents | null;
  now: Equivalents | null;
}): PaceRow[] {
  const { race, equivalents, now } = input;
  const answered = equivalents !== null;
  const near = (a: number, b: number) => Math.abs(a - b) < 0.5;
  return PACE_DISTANCES.map(({ label, meters }) => {
    const server = equivalents?.races.find((r) => near(r.meters, meters));
    const current = now?.races.find((r) => near(r.meters, meters));
    const pending = <T>(value: T | null): T | null | undefined =>
      answered ? value : undefined;
    const whole = pending(server?.danielsSeconds ?? null);
    return {
      label,
      meters,
      extrapolated: meters < 1500,
      evenSplit:
        race && meters <= race.meters + 0.5
          ? (race.seconds * meters) / race.meters
          : null,
      whole,
      perKm: typeof whole === "number" ? whole / (meters / 1000) : whole,
      perMile:
        typeof whole === "number" ? whole / (meters / MILE_METERS) : whole,
      now: race ? pending(current?.danielsSeconds ?? null) : null,
      riegel: race ? pending(server?.riegelSeconds ?? null) : null,
    };
  });
}
