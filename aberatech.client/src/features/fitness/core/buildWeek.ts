/**
 * The mileage build toward a Daniels plan: Daniels' rule for raising weekly
 * mileage, and a week shaped like phase I of his 1,500 m to 2-mile plan.
 *
 * Sources, all Jack Daniels:
 * Daniels writes in miles. The build works in kilometers, so each of his
 * miles is 1.609344 km here, and the comments keep his numbers.
 *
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

export const KM_PER_MILE = MILE_METERS / 1000;

/** The plans to build toward, by the miles in Daniels' names for them. */
export const PLAN_LEVELS = [45, 60] as const;

export type PlanMiles = (typeof PLAN_LEVELS)[number];

/** A Daniels plan's weekly distance in kilometers. */
export function planKm(miles: number): number {
  return miles * KM_PER_MILE;
}

/** Daniels changes the long run's share of the week at 40 miles. */
export const LONG_SHARE_CHANGE_KM = Math.round(40 * KM_PER_MILE);

/** The weeks the build takes, in kilometers. */
export const WEEK_KM: [number, number] = [5, 240];

export const HOLD_WEEKS = 4;
/** One mile for each run, at most 10 miles. */
export const STEP_KM_PER_RUN = KM_PER_MILE;
export const MAX_STEP_KM = 10 * KM_PER_MILE;
export const MIN_RUN_MINUTES = 30;
export const LONG_RUN_CAP_MINUTES = 150;
/** Seconds a kilometer: Daniels' 20 to 30 seconds a mile. */
export const MOD_FASTER_SECONDS: [number, number] = [
  20 / KM_PER_MILE,
  30 / KM_PER_MILE,
];

export type DayKind = "L" | "Q" | "E" | "Rest";

export interface BuildDay {
  day: string;
  kind: DayKind;
  /** What to run, in words. */
  session: string;
  km: number;
  minutes: number;
}

export interface BuildStep {
  /** Week number the level starts, counted from 1. */
  week: number;
  /** ISO date of the Monday that week starts. */
  starts: string;
  km: number;
  /** The Daniels plan this level opens, by its miles, if any. */
  opens: PlanMiles | null;
}

export interface BuildPlan {
  km: number;
  runs: number;
  stepKm: number;
  longShare: number;
  longKm: number;
  longCapped: boolean;
  otherKm: number;
  otherMinutes: number;
  shortRuns: boolean;
  days: BuildDay[];
  ladder: BuildStep[];
  easySecPerKm: number;
  modSecPerKm: [number, number];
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

function stepOf(runs: number): number {
  return Math.min(runs * STEP_KM_PER_RUN, MAX_STEP_KM);
}

/**
 * Levels from the current week to the last plan, each held 4 weeks. A level
 * within 1 km of a plan takes the plan's distance, so a start typed in whole
 * kilometers does not add a level for the rounding.
 */
export function ladder(km: number, runs: number, start: Date): BuildStep[] {
  const step = stepOf(runs);
  const top = planKm(PLAN_LEVELS[PLAN_LEVELS.length - 1]);
  const reached = (level: number, miles: number) =>
    Math.round(level) >= Math.round(planKm(miles));
  const steps: BuildStep[] = [];
  let level = km;
  let week = 1;
  const opened = new Set<PlanMiles>();
  for (;;) {
    const starts = new Date(start);
    starts.setUTCDate(starts.getUTCDate() + (week - 1) * 7);
    const opens =
      PLAN_LEVELS.filter((p) => reached(level, p) && !opened.has(p)).pop() ??
      null;
    if (opens !== null) {
      for (const p of PLAN_LEVELS) if (reached(level, p)) opened.add(p);
    }
    steps.push({ week, starts: iso(starts), km: Math.round(level), opens });
    if (reached(level, PLAN_LEVELS[PLAN_LEVELS.length - 1])) break;
    const next = Math.min(level + step, top);
    const plan = PLAN_LEVELS.map(planKm).find((p) => Math.abs(next - p) <= 1);
    level = plan ?? next;
    week += HOLD_WEEKS;
  }
  return steps;
}

export const WEEK_RANGE = `Distance a week: ${WEEK_KM[0]} to ${WEEK_KM[1]} km.`;

export function buildWeek(input: {
  km: number;
  runs: number;
  /** The Easy band, seconds a kilometer, fast and slow. */
  easy: [number, number];
  start: Date;
}): BuildPlan {
  const { km, runs, easy, start } = input;
  if (!(km >= WEEK_KM[0] && km <= WEEK_KM[1])) {
    throw new RangeError(WEEK_RANGE);
  }
  const kinds = layout(runs);
  const easySecPerKm = (easy[0] + easy[1]) / 2;
  const longShare = km <= LONG_SHARE_CHANGE_KM ? 0.3 : 0.25;
  const capKm = (LONG_RUN_CAP_MINUTES * 60) / easySecPerKm;
  const longKm = Math.min(km * longShare, capKm);
  const otherKm = (km - longKm) / (runs - 1);
  const otherMinutes = (otherKm * easySecPerKm) / 60;
  const minutes = (m: number) => (m * easySecPerKm) / 60;
  const strides = 8;
  const days = kinds.map((kind, i): BuildDay => {
    switch (kind) {
      case "L":
        return {
          day: DAY_NAMES[i],
          kind,
          session: "Long (L) run at Easy (E) pace",
          km: longKm,
          minutes: minutes(longKm),
        };
      case "Q":
        return {
          day: DAY_NAMES[i],
          kind,
          session: `E run with ${strides} strides (ST) in the middle`,
          km: otherKm,
          minutes: minutes(otherKm),
        };
      case "E":
        return {
          day: DAY_NAMES[i],
          kind,
          session: "E run",
          km: otherKm,
          minutes: minutes(otherKm),
        };
      default:
        return {
          day: DAY_NAMES[i],
          kind,
          session: "No running (an E day)",
          km: 0,
          minutes: 0,
        };
    }
  });
  return {
    km,
    runs,
    stepKm: stepOf(runs),
    longShare,
    longKm,
    longCapped: longKm < km * longShare,
    otherKm,
    otherMinutes,
    shortRuns: otherMinutes < MIN_RUN_MINUTES,
    days,
    ladder: ladder(km, runs, start),
    easySecPerKm,
    modSecPerKm: [
      easySecPerKm - MOD_FASTER_SECONDS[1],
      easySecPerKm - MOD_FASTER_SECONDS[0],
    ],
  };
}
