import type { Summary, TrainingPace } from "../api";

/**
 * Six pace bands out of Daniels' order, as a server might send them. The
 * numbers are invented.
 */
export const scrambledBands: TrainingPace[] = [
  {
    zone: "R",
    name: "Repetition",
    purpose: "speed",
    fastSecPerKm: 242,
    slowSecPerKm: 250,
  },
  {
    zone: "Mod",
    name: "Moderate",
    purpose: "steady runs",
    fastSecPerKm: 350,
    slowSecPerKm: 356,
  },
  {
    zone: "E",
    name: "Easy",
    purpose: "aerobic base",
    fastSecPerKm: 340,
    slowSecPerKm: 400,
  },
  {
    zone: "T",
    name: "Threshold",
    purpose: "tempo",
    fastSecPerKm: 286,
    slowSecPerKm: 300,
  },
  {
    zone: "M",
    name: "Marathon",
    purpose: "long efforts",
    fastSecPerKm: 305,
    slowSecPerKm: 330,
  },
  {
    zone: "I",
    name: "Interval",
    purpose: "repeats",
    fastSecPerKm: 260,
    slowSecPerKm: 270,
  },
];

/** A summary with those bands and a logged LT pace, or none. */
export function pacesSummary(
  ltSecondsPerKm: number | null,
  trainingPaces: TrainingPace[] = scrambledBands,
): Summary {
  return {
    anchor: null,
    settings: { startVdot: 45, treadmillGradePercent: 1, ltSecondsPerKm },
    trainingPaces,
  } as unknown as Summary;
}
