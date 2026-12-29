import type {
  FiledPredictionDocument,
  FiledRow,
  Filing,
  FilingPlanRequest,
  FilingResult,
  GoalForecast,
  Summary,
} from "./api";
import {
  ladder,
  MILE_METERS,
  nextMonday,
  PLAN_LEVELS,
  planKm,
} from "./buildWeek";
import { weekText } from "./format";

/** The plan the build opens. Neb, 2026-12-17: the build first, Daniels next. */
export const PLAN_NAME = "Daniels' 72 km (45-mile) 1,500 m to 2-mile plan";

/** Daniels' 1,500 m to 2-mile plan runs 24 weeks. */
export const PLAN_WEEKS = 24;

/** The runs a week the mileage build card starts at. */
export const BUILD_RUNS = 5;

/** A live forecast this far from the filed one, as a share of it, has moved. */
export const MOVED_SHARE = 0.01;

function iso(date: Date): string {
  return date.toISOString().slice(0, 10);
}

/**
 * The plan as the Training tab's mileage build states it today: the log's
 * week, raised to 72 km (45 miles) by Daniels' rule, then his 24-week plan. The
 * hours are at Easy pace. A filing keeps whole miles, as Daniels states the
 * plan. Null without an Easy pace or a logged week.
 */
export function filingPlan(
  summary: Summary,
  today: Date = new Date(),
): FilingPlanRequest | null {
  const band = summary.trainingPaces.find((p) => p.zone === "E");
  const hours = summary.measuredDose?.runningHours ?? 0;
  if (!band || hours <= 0) return null;

  const easy =
    (((band.fastSecPerKm + band.slowSecPerKm) / 2) * MILE_METERS) / 1000;
  const startMiles = Math.max(3, Math.round((hours * 3600) / easy));
  const target = PLAN_LEVELS[0];
  const steps = ladder(planKm(startMiles), BUILD_RUNS, nextMonday(today));
  const opens = steps.find((s) => s.opens === target) ?? steps[0];

  const buildEnds = new Date(`${opens.starts}T00:00:00Z`);
  const planEnds = new Date(buildEnds);
  planEnds.setUTCDate(planEnds.getUTCDate() + PLAN_WEEKS * 7 - 1);

  return {
    name: PLAN_NAME,
    startHours: Math.round(hours * 10) / 10,
    targetHours: Math.round(((target * easy) / 3600) * 10) / 10,
    startMiles,
    targetMiles: target,
    buildEndsOn: iso(buildEnds),
    planEndsOn: iso(planEnds),
  };
}

/** The newest filing's word on one goal row. */
export function filedRowFor(
  filing: Filing | null,
  metric: string | null,
): FiledRow | null {
  if (!filing || !metric) return null;
  return filing.filing.rows.find((r) => r.metric === metric) ?? null;
}

export function resultFor(filing: Filing, key: string): FilingResult | null {
  return filing.results.find((r) => r.key === key) ?? null;
}

/**
 * How far the live forecast has moved from the filed one, in the row's
 * unit: positive is a higher number. Null when either has no projection or
 * the move is under 1% of the filed value.
 */
export function moved(
  filed: FiledRow,
  live: GoalForecast | null | undefined,
): number | null {
  if (filed.predicted === null || live?.projected == null) return null;
  const change = live.projected - filed.predicted;
  return Math.abs(change) >= Math.abs(filed.predicted) * MOVED_SHARE
    ? change
    : null;
}

/** The count of filed goals whose live forecast has moved since. */
export function movedCount(
  filing: Filing,
  live: Map<string, GoalForecast | null | undefined>,
): number {
  return filing.filing.rows.filter((r) => moved(r, live.get(r.metric)) !== null)
    .length;
}

/** Tier counts for the summary line. */
export function tierCounts(filing: Filing): {
  running: number;
  tertiary: number;
} {
  const rows = filing.filing.rows;
  return {
    running: rows.filter((r) => r.tier !== "tertiary").length,
    tertiary: rows.filter((r) => r.tier === "tertiary").length,
  };
}

/**
 * What a filing assumed, so a score is read against the inputs that made it:
 * the running week, what rode along beside it, and every model factor.
 */
export function assumptionsText(
  document: FiledPredictionDocument,
): string | null {
  const { week, factors } = document;
  if (!week || !factors) return null;
  const names = (on: boolean) =>
    factors
      .filter((f) => f.on === on)
      .map((f) => f.name.toLowerCase())
      .join(", ");
  const on = names(true);
  const off = names(false);
  return [
    `${weekText(week.runningHours, week.liftingHours, week.cardio)}, from ${week.basis}.`,
    `Your log's last 8 weeks show ${week.loggedRunningHours.toFixed(1)} h of running.`,
    on ? `Factors on: ${on}.` : "",
    off ? `Off: ${off}.` : "",
  ]
    .filter(Boolean)
    .join(" ");
}
