/**
 * The mileage build toward a Daniels plan: Daniels' rule for raising weekly
 * mileage, and a week shaped like phase I of his 1,500 m to 2-mile plan.
 *
 * Sources, all Jack Daniels:
 * - Raise the week by as many miles as runs in it, at most 10, and hold each
 *   level at least 4 weeks (V.O2, "Increasing weekly mileage", 17 Jul 2015).
 * - Q1 is the long (L) run, Q2 and Q3 go Monday and Thursday or Tuesday and
 *   Friday, an E day may be no running, and a non-Q run lasts at least 30
 *   minutes (Daniels' Running Formula, 4th ed., p. 181).
 * - Phase I quality days are E running with strides, as in Table 12.1 weeks
 *   1 to 6, where weeks 4 and 6 replace the L run with 40 minutes Mod
 *   (4th ed. p. 182). Mod is 20 to 30 seconds a mile faster than E (p. 181).
 * - The L run is 30% of the week at 40 miles or less, 25% above, and never
 *   over 150 minutes (3rd ed. p. 243).
 */

export const MILE_METERS = 1609.344;

/** The plans to build toward: Daniels' 45 and 60 mile weeks. */
export const PLAN_LEVELS = [45, 60] as const;

export const HOLD_WEEKS = 4;
export const MAX_STEP_MILES = 10;
export const MIN_RUN_MINUTES = 30;
export const LONG_RUN_CAP_MINUTES = 150;
export const MOD_FASTER_SECONDS: [number, number] = [20, 30];

export type DayKind = "L" | "Q" | "E" | "Rest";

export interface BuildDay {
  day: string;
  kind: DayKind;
  /** What to run, in words. */
  session: string;
  miles: number;
  minutes: number;
}

export interface BuildStep {
  /** Week number the level starts, counted from 1. */
  week: number;
  /** ISO date of the Monday that week starts. */
  starts: string;
  miles: number;
  /** The Daniels plan this level opens, if any. */
  opens: number | null;
}

export interface BuildPlan {
  miles: number;
  runs: number;
  stepMiles: number;
  longShare: number;
  longMiles: number;
  longCapped: boolean;
  otherMiles: number;
  otherMinutes: number;
  shortRuns: boolean;
  days: BuildDay[];
  ladder: BuildStep[];
  easySecPerMile: number;
  modSecPerMile: [number, number];
}

const DAY_NAMES = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

/**
 * Which days run, Sunday first. Q2 and Q3 sit on Monday and Thursday when
 * five or more days run, else Tuesday and Friday, as on p. 181.
 */
export function layout(runs: number): DayKind[] {
  switch (runs) {
    case 7:
      return ["L", "Q", "E", "E", "Q", "E", "E"];
    case 6:
      return ["L", "Q", "E", "E", "Q", "E", "Rest"];
    case 5:
      return ["L", "Q", "E", "Rest", "Q", "E", "Rest"];
    case 4:
      return ["L", "Rest", "Q", "Rest", "E", "Q", "Rest"];
    case 3:
      return ["L", "Rest", "Q", "Rest", "Rest", "Q", "Rest"];
    default:
      throw new RangeError("Runs a week: 3 to 7.");
  }
}

/** The Monday on or after a date, as an ISO date. */
export function nextMonday(from: Date): Date {
  const d = new Date(
    Date.UTC(from.getFullYear(), from.getMonth(), from.getDate()),
  );
  const add = (8 - d.getUTCDay()) % 7;
  d.setUTCDate(d.getUTCDate() + add);
  return d;
}

function iso(d: Date): string {
  return d.toISOString().slice(0, 10);
}

/** Levels from the current week to 60 miles, each held 4 weeks. */
export function ladder(miles: number, runs: number, start: Date): BuildStep[] {
  const step = Math.min(runs, MAX_STEP_MILES);
  const top = PLAN_LEVELS[PLAN_LEVELS.length - 1];
  const steps: BuildStep[] = [];
  let level = Math.round(miles);
  let week = 1;
  const opened = new Set<number>();
  for (;;) {
    const starts = new Date(start);
    starts.setUTCDate(starts.getUTCDate() + (week - 1) * 7);
    const opens =
      PLAN_LEVELS.filter((p) => level >= p && !opened.has(p)).pop() ?? null;
    if (opens !== null) {
      for (const p of PLAN_LEVELS) if (level >= p) opened.add(p);
    }
    steps.push({ week, starts: iso(starts), miles: level, opens });
    if (level >= top) break;
    level = Math.min(level + step, top);
    week += HOLD_WEEKS;
  }
  return steps;
}

export function buildWeek(input: {
  miles: number;
  runs: number;
  /** The Easy band, seconds a mile, fast and slow. */
  easy: [number, number];
  start: Date;
}): BuildPlan {
  const { miles, runs, easy, start } = input;
  if (!(miles >= 3 && miles <= 150)) {
    throw new RangeError("Miles a week: 3 to 150.");
  }
  const kinds = layout(runs);
  const easySecPerMile = (easy[0] + easy[1]) / 2;
  const longShare = miles <= 40 ? 0.3 : 0.25;
  const capMiles = (LONG_RUN_CAP_MINUTES * 60) / easySecPerMile;
  const longMiles = Math.min(miles * longShare, capMiles);
  const otherMiles = (miles - longMiles) / (runs - 1);
  const otherMinutes = (otherMiles * easySecPerMile) / 60;
  const minutes = (m: number) => (m * easySecPerMile) / 60;
  const strides = 8;
  const days = kinds.map((kind, i): BuildDay => {
    switch (kind) {
      case "L":
        return {
          day: DAY_NAMES[i],
          kind,
          session: "Long (L) run at Easy (E) pace",
          miles: longMiles,
          minutes: minutes(longMiles),
        };
      case "Q":
        return {
          day: DAY_NAMES[i],
          kind,
          session: `E run with ${strides} strides (ST) in the middle`,
          miles: otherMiles,
          minutes: minutes(otherMiles),
        };
      case "E":
        return {
          day: DAY_NAMES[i],
          kind,
          session: "E run",
          miles: otherMiles,
          minutes: minutes(otherMiles),
        };
      default:
        return {
          day: DAY_NAMES[i],
          kind,
          session: "No running (an E day)",
          miles: 0,
          minutes: 0,
        };
    }
  });
  return {
    miles,
    runs,
    stepMiles: Math.min(runs, MAX_STEP_MILES),
    longShare,
    longMiles,
    longCapped: longMiles < miles * longShare,
    otherMiles,
    otherMinutes,
    shortRuns: otherMinutes < MIN_RUN_MINUTES,
    days,
    ladder: ladder(miles, runs, start),
    easySecPerMile,
    modSecPerMile: [
      easySecPerMile - MOD_FASTER_SECONDS[1],
      easySecPerMile - MOD_FASTER_SECONDS[0],
    ],
  };
}
