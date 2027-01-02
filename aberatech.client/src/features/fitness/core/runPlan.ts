import { afterPress } from "./press";

/** One step of a run, set by time or by meters. Speeds are slowest first, paces fastest first. */
export interface PlannedStep {
  text: string;
  seconds: number | null;
  meters: number | null;
  kmhLow: number | null;
  kmhHigh: number | null;
  paceFast: number | null;
  paceSlow: number | null;
  intensity: string | null;
  /** The step's pace letter, E to R. Null for a stride, a walk, or a jog. */
  zone: string | null;
  /** The name is none this site knows, so the numbers are the calendar's own. */
  unknown: boolean;
}

/** How far the calendar's own numbers are behind the VDOT today. */
export interface CalendarLag {
  /** Runs from today on with a paced step the calendar has at other numbers. */
  runs: number;
  /** Steps from today on whose name this site does not know. */
  unknownSteps: number;
  /**
   * One step as the calendar has it, when a run is behind: an Easy step when
   * one differs, and otherwise the first step that differs.
   */
  was: PlannedStep | null;
  /** That step at the VDOT today. */
  gives: PlannedStep | null;
  /** An Easy step at the VDOT today. */
  now: PlannedStep;
}

export interface PlannedSet {
  times: number;
  steps: PlannedStep[];
}

export interface PlannedRun {
  /** yyyy-mm-dd, the athlete's own day. */
  date: string;
  kind: string;
  minutes: number | null;
  /** An estimate. The plan sets runs by time. */
  kilometers: number | null;
  sets: PlannedSet[];
}

/** The running plan as the page holds it. */
export type RunPlan =
  | { status: "loading" }
  | { status: "unconfigured" }
  | { status: "failed" }
  | {
      status: "ready";
      runs: PlannedRun[];
      behind?: CalendarLag | null;
      /** The VDOT and the incline the server set the runs' speeds from. */
      vdot?: number | null;
      gradePercent?: number | null;
      /** Whether this copy of the site writes those speeds to the calendar. */
      writes?: boolean;
      /** The words of the last write, when it failed. */
      writeFailed?: string | null;
    };

export const runPlanUrl = "/api/fitness/plan";

/**
 * The plan as of the reader's day. A run on that day or after it carries the
 * speeds of the VDOT on file. An earlier run keeps the calendar's text.
 */
export async function fetchRunPlan(today = localToday()): Promise<RunPlan> {
  try {
    const response = await fetch(`${runPlanUrl}?today=${today}`);
    if (!response.ok) return { status: "failed" };
    const body = (await response.json()) as {
      configured: boolean;
      runs: PlannedRun[];
      behind?: CalendarLag | null;
      vdot?: number | null;
      gradePercent?: number | null;
      writes?: boolean;
      writeFailed?: string | null;
    };
    await afterPress();
    return body.configured
      ? {
          status: "ready",
          runs: body.runs,
          behind: body.behind ?? null,
          vdot: body.vdot ?? null,
          gradePercent: body.gradePercent ?? null,
          writes: body.writes ?? false,
          writeFailed: body.writeFailed ?? null,
        }
      : { status: "unconfigured" };
  } catch {
    return { status: "failed" };
  }
}

const DAY_MS = 86_400_000;

const utc = (iso: string) => Date.parse(`${iso}T00:00:00Z`);

export function addDays(iso: string, days: number): string {
  return new Date(utc(iso) + days * DAY_MS).toISOString().slice(0, 10);
}

/** The Sunday that opens the day's week. Daniels' weeks run Sunday to Saturday. */
export function weekStart(iso: string): string {
  return addDays(iso, -new Date(utc(iso)).getUTCDay());
}

/** Today where the reader is. */
export function localToday(now: Date = new Date()): string {
  return now.toLocaleDateString("en-CA");
}

/** "Tuesday 5 January". */
export function dayName(iso: string): string {
  const date = new Date(utc(iso));
  const weekday = date.toLocaleDateString("en-US", {
    weekday: "long",
    timeZone: "UTC",
  });
  return `${weekday} ${shortDay(iso, "long")}`;
}

/** "5 Jan", or "5 January". */
export function shortDay(iso: string, month: "short" | "long" = "short") {
  const date = new Date(utc(iso));
  const name = date.toLocaleDateString("en-US", { month, timeZone: "UTC" });
  return `${date.getUTCDate()} ${name}`;
}

export interface PlanWeek {
  number: number;
  /** Its Sunday. */
  start: string;
  end: string;
  runs: PlannedRun[];
  minutes: number;
  kilometers: number;
}

/** Every week from the first run's to the last run's, a week off included. */
export function planWeeks(runs: PlannedRun[]): PlanWeek[] {
  if (runs.length === 0) return [];
  const last = weekStart(runs[runs.length - 1].date);
  const weeks: PlanWeek[] = [];
  for (
    let start = weekStart(runs[0].date);
    start <= last;
    start = addDays(start, 7)
  ) {
    const end = addDays(start, 6);
    const held = runs.filter((r) => r.date >= start && r.date <= end);
    weeks.push({
      number: weeks.length + 1,
      start,
      end,
      runs: held,
      minutes: held.reduce((sum, r) => sum + (r.minutes ?? 0), 0),
      kilometers: held.reduce((sum, r) => sum + (r.kilometers ?? 0), 0),
    });
  }
  return weeks;
}

/** The week to show for a day: its own, else the first or the last. */
export function weekFor(weeks: PlanWeek[], day: string): PlanWeek | undefined {
  return (
    weeks.find((w) => day <= w.end) ?? weeks[weeks.length - 1] ?? undefined
  );
}

/** Minutes the plan asks for in the day's week, and null outside the plan. */
export function plannedThisWeek(plan: RunPlan, today: string): number | null {
  if (plan.status !== "ready") return null;
  const week = planWeeks(plan.runs).find(
    (w) => today >= w.start && today <= w.end,
  );
  return week ? week.minutes : null;
}

/** A total: "4 h 05 min", or "50 min". One run stays in minutes, as on his watch. */
export function duration(minutes: number): string {
  const whole = Math.round(minutes);
  if (whole < 60) return `${whole} min`;
  const rest = whole % 60;
  const hours = `${Math.floor(whole / 60)} h`;
  return rest === 0 ? hours : `${hours} ${String(rest).padStart(2, "0")} min`;
}

const clock = (seconds: number) =>
  `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, "0")}`;

/**
 * "9.0 to 8.0 km/h", and null for a step run by feel. The faster end is
 * first, as in paceLabel, so a step's speed and pace read in one direction.
 */
export function speedLabel(step: PlannedStep): string | null {
  if (step.kmhLow === null || step.kmhHigh === null) return null;
  const low = step.kmhLow.toFixed(1);
  const high = step.kmhHigh.toFixed(1);
  return low === high ? `${low} km/h` : `${high} to ${low} km/h`;
}

/** "6:40 to 7:30/km", the faster end first as Daniels prints a band. */
export function paceLabel(step: PlannedStep): string | null {
  if (step.paceFast === null || step.paceSlow === null) return null;
  const fast = clock(step.paceFast);
  const slow = clock(step.paceSlow);
  return fast === slow ? `${fast}/km` : `${fast} to ${slow}/km`;
}

const REPEAT = /^(Run|Jog) (\d+) in (\d+) s$/;

/** A step with a treadmill speed ends ", incline 1": the grade of that speed. */
const INCLINE = /, incline (\d{1,2}(?:\.\d)?)$/;

/** The treadmill incline a step's km/h is for, in percent. Null when it names none. */
export function stepIncline(step: PlannedStep): number | null {
  const incline = INCLINE.exec(step.text);
  return incline ? Number(incline[1]) : null;
}

/** A step's words without its incline: "Easy", or "Run 200 in 54 s". */
export const stepText = (step: PlannedStep) => step.text.replace(INCLINE, "");

/**
 * The one incline every treadmill speed in the plan is for. Null when a
 * speed names none, or two speeds name different ones.
 */
export function planIncline(runs: PlannedRun[]): number | null {
  const inclines = new Set(
    runs
      .flatMap((run) => run.sets.flatMap((set) => set.steps))
      .filter((step) => step.kmhLow !== null)
      .map(stepIncline),
  );
  const [only] = inclines;
  return inclines.size === 1 ? (only ?? null) : null;
}

const QUALITY = /^(Q[1-9]) (\S.*)$/;

/**
 * Daniels' label for a quality session, Q1 to Q3, apart from what the run
 * is. An E day carries no label.
 */
export function qualityOf(run: PlannedRun): {
  label: string | null;
  name: string;
} {
  const quality = QUALITY.exec(run.kind);
  return quality
    ? { label: quality[1], name: quality[2] }
    : { label: null, name: run.kind };
}

/**
 * A step's amount and its name, time first. A repetition is written "Run 200
 * in 54 s" and ends at 200 m, so it reads "54 s" and "Run 200 m".
 */
export function stepLabel(step: PlannedStep): { amount: string; name: string } {
  const text = stepText(step);
  const repeat = REPEAT.exec(text);
  if (repeat)
    return { amount: `${repeat[3]} s`, name: `${repeat[1]} ${repeat[2]} m` };
  if (step.meters !== null) return { amount: `${step.meters} m`, name: text };
  const seconds = step.seconds ?? 0;
  return {
    amount: seconds < 60 ? `${seconds} s` : `${Math.round(seconds / 60)} min`,
    name: text,
  };
}

/** Whether a run is more than one step at one pace. */
export const hasSteps = (run: PlannedRun) =>
  run.sets.some((set) => set.times > 1) ||
  run.sets.flatMap((set) => set.steps).length > 1;

/** The speeds to set on the treadmill in one run, once each, recoveries left out. */
export function treadmillSpeeds(run: PlannedRun): PlannedStep[] {
  const seen = new Map<string, PlannedStep>();
  for (const step of run.sets.flatMap((set) => set.steps)) {
    const speed = speedLabel(step);
    if (speed && step.intensity !== "recovery" && !seen.has(speed))
      seen.set(speed, step);
  }
  return [...seen.values()];
}

/** What a speed is for: "Easy", or "Run 200 m". */
export const speedName = (step: PlannedStep) => stepLabel(step).name;

/** Hours of a run at interval or repetition pace: the timed work, no recovery. */
function hardHours(run: PlannedRun): number {
  return run.sets.reduce(
    (sum, set) =>
      sum +
      set.times *
        set.steps.reduce((inner, step) => {
          if (step.intensity !== "interval" || step.kmhLow === null)
            return inner;
          if (step.meters !== null)
            return inner + step.meters / 1000 / step.kmhLow;
          return inner + (step.seconds ?? 0) / 3600;
        }, 0),
    0,
  );
}

/** The plan's average week in hours, for the forecast. */
export function averageWeek(runs: PlannedRun[]) {
  const weeks = planWeeks(runs);
  if (weeks.length === 0) return null;
  const hours = weeks.reduce((sum, w) => sum + w.minutes, 0) / 60;
  const hard = runs.reduce((sum, run) => sum + hardHours(run), 0);
  const round = (x: number) => Math.round((x / weeks.length) * 100) / 100;
  return {
    weeks: weeks.length,
    hours: round(hours),
    intervalHours: round(hard),
  };
}

export interface PlanLevel {
  first: PlanWeek;
  last: PlanWeek;
  kilometers: number;
  /** The average week's minutes. */
  minutes: number;
}

/** Weeks of the same mileage, together. A week within 2 km holds the level. */
export function planLevels(weeks: PlanWeek[]): PlanLevel[] {
  const groups: PlanWeek[][] = [];
  for (const week of weeks) {
    const group = groups[groups.length - 1];
    if (group && Math.abs(group[0].kilometers - week.kilometers) <= 2)
      group.push(week);
    else groups.push([week]);
  }
  const mean = (values: number[]) =>
    values.reduce((sum, v) => sum + v, 0) / values.length;
  return groups.map((group) => ({
    first: group[0],
    last: group[group.length - 1],
    kilometers: mean(group.map((w) => w.kilometers)),
    minutes: mean(group.map((w) => w.minutes)),
  }));
}

/** The runs on a day or after it. */
export const runsFrom = (runs: PlannedRun[], day: string) =>
  runs.filter((run) => run.date >= day);

/** Each named pace in the plan with its treadmill speed, fastest last. */
export function planPaces(
  runs: PlannedRun[],
): { name: string; step: PlannedStep }[] {
  const seen = new Map<string, { step: PlannedStep; meters: number[] }>();
  for (const step of runs.flatMap((r) => r.sets.flatMap((s) => s.steps))) {
    if (step.intensity === "recovery" || step.kmhLow === null) continue;
    const key = `${speedLabel(step)} ${paceLabel(step)}`;
    const pace = seen.get(key) ?? { step, meters: [] };
    seen.set(key, pace);
    const repeat = REPEAT.exec(stepText(step));
    if (repeat) pace.meters.push(Number(repeat[2]));
  }
  return [...seen.values()]
    .sort((a, b) => (a.step.kmhLow ?? 0) - (b.step.kmhLow ?? 0))
    .map(({ step, meters }) => {
      const shortest = Math.min(...meters);
      const longest = Math.max(...meters);
      return {
        step,
        name:
          shortest < longest
            ? `Run ${shortest} to ${longest} m`
            : stepLabel(step).name,
      };
    });
}
