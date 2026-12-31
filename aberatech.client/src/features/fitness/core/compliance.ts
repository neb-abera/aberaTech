import type { DayVolume } from "./api";
import { addDays, type PlannedRun } from "./runPlan";

/** How much of the written plan's running the log shows was done. */
export interface MeasuredCompliance {
  /** Logged minutes over planned minutes, at most 1. */
  share: number;
  /** Running and rucking: the log's daily minutes hold both. */
  loggedMinutes: number;
  plannedMinutes: number;
  /** The plan's first day, yyyy-mm-dd. */
  from: string;
  /** Yesterday: today is not over. */
  through: string;
}

/**
 * Compliance measured instead of guessed: the minutes the log holds against
 * the minutes the plan asked for, from its first day through yesterday. Null
 * until a planned day has passed. Neb, 2026-11-13.
 */
export function measureCompliance(
  runs: PlannedRun[],
  daily: DayVolume[],
  today: string,
): MeasuredCompliance | null {
  const through = addDays(today, -1);
  const planned = runs.filter(
    (run) => (run.minutes ?? 0) > 0 && run.date <= through,
  );
  if (planned.length === 0) return null;

  const from = planned[0].date;
  const plannedMinutes = planned.reduce((sum, r) => sum + (r.minutes ?? 0), 0);
  const loggedMinutes = daily
    .filter((d) => d.date >= from && d.date <= through)
    .reduce((sum, d) => sum + d.minutes, 0);

  return {
    share: Math.min(1, loggedMinutes / plannedMinutes),
    loggedMinutes,
    plannedMinutes,
    from,
    through,
  };
}
