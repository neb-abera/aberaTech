import type {
  FiledPredictionDocument,
  FiledRow,
  Filing,
  FilingPlanRequest,
  FilingResult,
  GoalForecast,
  Summary,
} from "./api";
import { weekText } from "./format";
import { addDays, planWeeks, type RunPlan } from "./runPlan";

const KM_PER_MILE = 1.609344;

/** Daniels' 1,500 m to 2-mile plan runs 24 weeks. It follows the calendar's last week. */
export const PLAN_WEEKS = 24;

/** A live forecast this far from the filed one, as a share of it, has moved. */
export const MOVED_SHARE = 0.01;

/**
 * The running plan as a filing keeps it: the week the log shows now, the
 * largest week on the calendar, and Daniels' 24 weeks after the last one.
 * A filing keeps whole miles, as Daniels states the plan. Null without an
 * Easy pace, a logged week, or a plan.
 */
export function filingPlan(
  summary: Summary,
  plan: RunPlan,
): FilingPlanRequest | null {
  const band = summary.trainingPaces.find((p) => p.zone === "E");
  const hours = summary.measuredDose?.runningHours ?? 0;
  if (!band || hours <= 0 || plan.status !== "ready") return null;

  const weeks = planWeeks(plan.runs);
  if (weeks.length === 0) return null;
  const peak = weeks.reduce((a, b) => (b.kilometers > a.kilometers ? b : a));
  const miles = Math.round(peak.kilometers / KM_PER_MILE);
  const easySecPerKm = (band.fastSecPerKm + band.slowSecPerKm) / 2;
  const buildEndsOn = addDays(weeks[weeks.length - 1].start, 7);
  const tenth = (x: number) => Math.round(x * 10) / 10;

  return {
    name: `Daniels' ${Math.round(peak.kilometers)} km (${miles}-mile) 1,500 m to 2-mile plan`,
    startHours: tenth(hours),
    targetHours: tenth(peak.minutes / 60),
    startMiles: Math.round((hours * 3600) / easySecPerKm / KM_PER_MILE),
    targetMiles: miles,
    buildEndsOn,
    planEndsOn: addDays(buildEndsOn, PLAN_WEEKS * 7 - 1),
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
