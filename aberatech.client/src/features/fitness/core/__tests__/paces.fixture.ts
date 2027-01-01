import type { Summary, TrainingPace } from "../api";

/**
 * Six pace bands out of Daniels' order, as a server might send them. The
 * numbers are invented. Each band carries the server's treadmill km/h at 1%
 * incline, and Repetition carries its repeat times.
 */
export const scrambledBands: TrainingPace[] = [
  {
    zone: "R",
    name: "Repetition",
    purpose: "speed",
    fastSecPerKm: 242,
    slowSecPerKm: 250,
    kmhLow: 13.8,
    kmhHigh: 14.2,
    repeats: [
      { meters: 200, fastSeconds: 48, slowSeconds: 50 },
      { meters: 400, fastSeconds: 97, slowSeconds: 100 },
    ],
  },
  {
    zone: "Mod",
    name: "Moderate",
    purpose: "steady runs",
    fastSecPerKm: 350,
    slowSecPerKm: 356,
    kmhLow: 9.7,
    kmhHigh: 9.8,
  },
  {
    zone: "E",
    name: "Easy",
    purpose: "aerobic base",
    fastSecPerKm: 340,
    slowSecPerKm: 400,
    kmhLow: 8.6,
    kmhHigh: 10.1,
  },
  {
    zone: "T",
    name: "Threshold",
    purpose: "tempo",
    fastSecPerKm: 286,
    slowSecPerKm: 300,
    kmhLow: 11.5,
    kmhHigh: 12.0,
  },
  {
    zone: "M",
    name: "Marathon",
    purpose: "long efforts",
    fastSecPerKm: 305,
    slowSecPerKm: 330,
    kmhLow: 10.4,
    kmhHigh: 11.3,
  },
  {
    zone: "I",
    name: "Interval",
    purpose: "repeats",
    fastSecPerKm: 260,
    slowSecPerKm: 270,
    kmhLow: 12.8,
    kmhHigh: 13.2,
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
