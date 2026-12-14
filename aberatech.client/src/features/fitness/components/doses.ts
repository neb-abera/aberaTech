/** A week of training the Plan tab can start from. */
export interface WeekPreset {
  label: string;
  weeklyHours: number;
  strengthHours: number;
  source: string;
}

/** Neb's default, 2026-11-03: eight hours of running and three of lifting. */
export const ATHLETIC: WeekPreset = {
  label: "Athletic",
  weeklyHours: 8,
  strengthHours: 3,
  source: "8 h running, 3 h lifting",
};

/**
 * The Evoke Endurance Military Athlete Foundational Plan v1.1, averaged over
 * its 41 weeks (2026-11-02 to 2027-08-15) from the TrainingPeaks export:
 * running 3.9 h a week (3.0 at the start, 6.6 at the peak) plus 0.3 h of
 * rucking, and 2.5 h of strength, muscular endurance and core.
 */
export const EVOKE: WeekPreset = {
  label: "Evoke plan",
  weeklyHours: 4.2,
  strengthHours: 2.5,
  source: "41-week average: 3.9 h running, 0.3 h rucking, 2.5 h strength",
};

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
): WeekOption[] {
  const named = [...(goals ? [goals] : []), ATHLETIC, EVOKE].map((preset) => ({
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
