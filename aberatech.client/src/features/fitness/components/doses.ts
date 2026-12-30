import { averageWeek, type PlannedRun } from "../core/runPlan";

/** A week of training the Plan tab can start from. */
export interface WeekPreset {
  label: string;
  weeklyHours: number;
  strengthHours: number;
  source: string;
  /** Hours at repetition pace, when the week states them. The rest is easy. */
  intervalHours?: number;
  /** The week is a written training plan's, so compliance applies. */
  written?: boolean;
}

/** Neb's default, 2026-11-03: eight hours of running and three of lifting. */
export const ATHLETIC: WeekPreset = {
  label: "Athletic",
  weeklyHours: 8,
  strengthHours: 3,
  source: "8 h running, 3 h lifting",
};

/**
 * The Daniels plan's average week, from the calendar as it stands. The plan
 * holds no lifting, so strength is what the log shows.
 */
export function danielsWeek(
  runs: PlannedRun[],
  loggedStrengthHours: number,
): WeekPreset | null {
  const week = averageWeek(runs);
  if (!week || week.hours === 0) return null;
  return {
    label: "Daniels plan",
    weeklyHours: week.hours,
    strengthHours: Math.round(loggedStrengthHours * 100) / 100,
    intervalHours: week.intervalHours,
    source: `${week.weeks}-week average from the calendar, lifting from your log`,
    written: true,
  };
}

/**
 * Hour totals beyond the named weeks. Strength stays what the week already
 * holds. 33 h is the model's full-time athlete (DoseResponse.EliteStrain),
 * a constant the code carries without a source.
 */
export const HOUR_TOTALS = [3, 5, 6, 7, 10, 12, 15, 20, 25, 33] as const;

/**
 * The week the Goals tab forecasts with: the running hours saved there, and
 * the lifting the log shows. The Forecast opens on it, so both tabs model
 * one week until a what-if moves it.
 */
export function goalsWeek(
  savedHours: number,
  loggedStrengthHours: number,
): WeekPreset {
  return {
    label: "Goals tab week",
    weeklyHours: savedHours,
    strengthHours: Math.round(loggedStrengthHours * 100) / 100,
    source: "running hours saved on the Goals tab, lifting from your log",
  };
}

/** One entry of the week dropdown. Null strength keeps the current hours. */
export interface WeekOption {
  key: string;
  label: string;
  weeklyHours: number;
  strengthHours: number | null;
  preset?: WeekPreset;
}

/** The named weeks first, then the log, then the hour totals. */
export function weekOptions(
  logged: WeekPreset | null,
  goals: WeekPreset | null = null,
  daniels: WeekPreset | null = null,
): WeekOption[] {
  const named = [
    ...(goals ? [goals] : []),
    ATHLETIC,
    ...(daniels ? [daniels] : []),
  ].map((preset) => ({
    key: preset.label,
    label: `${preset.label}: ${preset.weeklyHours} h run, ${preset.strengthHours} h strength`,
    weeklyHours: preset.weeklyHours,
    strengthHours: preset.strengthHours,
    preset,
  }));
  const log =
    logged && logged.weeklyHours > 0
      ? [
          {
            key: "log",
            label: `Your logged week: ${logged.weeklyHours} h run, ${logged.strengthHours} h strength`,
            weeklyHours: logged.weeklyHours,
            strengthHours: logged.strengthHours,
            preset: logged,
          },
        ]
      : [];
  const totals = HOUR_TOTALS.map((hours) => ({
    key: `total-${hours}`,
    label:
      hours === 33
        ? "33 h run: the model's full-time athlete"
        : `${hours} h run`,
    weeklyHours: hours,
    strengthHours: null,
  }));
  return [...named, ...log, ...totals];
}
