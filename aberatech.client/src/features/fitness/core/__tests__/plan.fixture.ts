import type { PlannedRun, PlannedStep } from "../runPlan";

// Every run here is invented. The athlete's plan stays on his calendar.
// The shape is the calendar's: each speed names its treadmill incline, a
// quality session is named Q1 to Q3, and every other run is an E day.

const step = (partial: Partial<PlannedStep>): PlannedStep => ({
  text: "Easy",
  seconds: null,
  meters: null,
  kmhLow: null,
  kmhHigh: null,
  paceFast: null,
  paceSlow: null,
  intensity: null,
  ...partial,
});

export const easyStep = (minutes: number, text = "Easy, incline 1") =>
  step({
    text,
    seconds: minutes * 60,
    kmhLow: 8,
    kmhHigh: 9,
    paceFast: 400,
    paceSlow: 450,
  });

export const easyRun = (
  date: string,
  minutes: number,
  kilometers: number,
  kind = "E day",
): PlannedRun => ({
  date,
  kind,
  minutes,
  kilometers,
  sets: [{ times: 1, steps: [easyStep(minutes)] }],
});

/** 20 min easy, 6 times 200 m with a jog, 10 min easy. */
export const repsRun = (date: string): PlannedRun => ({
  date,
  kind: "Q2 Repetitions",
  minutes: 45,
  kilometers: 7,
  sets: [
    { times: 1, steps: [easyStep(20)] },
    {
      times: 6,
      steps: [
        step({
          text: "Run 200 in 60 s, incline 1",
          meters: 200,
          kmhLow: 12,
          kmhHigh: 12,
          paceFast: 295,
          paceSlow: 305,
          intensity: "interval",
        }),
        step({
          text: "Jog 200 in 90 s, incline 1",
          meters: 200,
          kmhLow: 8,
          kmhHigh: 8,
          intensity: "recovery",
        }),
      ],
    },
    { times: 1, steps: [easyStep(10)] },
  ],
});

/** Sunday 7 June 2026 to Saturday 20 June: two weeks of 22 and 30 km. */
export const twoWeeks: PlannedRun[] = [
  easyRun("2026-06-07", 60, 9, "Q1 Long run"),
  repsRun("2026-06-09"),
  easyRun("2026-06-11", 40, 6),
  easyRun("2026-06-14", 70, 10, "Q1 Long run"),
  repsRun("2026-06-16"),
  easyRun("2026-06-18", 85, 13),
];
