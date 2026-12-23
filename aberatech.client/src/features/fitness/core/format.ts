import type { CardioWeek } from "./api";
/** Seconds to m:ss or h:mm:ss, for race times and durations. */
export function formatSeconds(totalSeconds: number): string {
  const seconds = Math.round(totalSeconds);
  const h = Math.floor(seconds / 3600);
  const m = Math.floor((seconds % 3600) / 60);
  const s = seconds % 60;
  if (h > 0) {
    return `${h}:${String(m).padStart(2, "0")}:${String(s).padStart(2, "0")}`;
  }
  return `${m}:${String(s).padStart(2, "0")}`;
}

/** Seconds-per-km to a m:ss/km pace label. */
export function formatPace(secPerKm: number): string {
  return `${formatSeconds(secPerKm)}/km`;
}

/** Kilograms to a whole-pound label, for a lifter who thinks in pounds. */
export function kgToLb(kg: number): number {
  return kg * 2.2046226218;
}

export function lbToKg(lb: number): number {
  return lb / 2.2046226218;
}

/** Months-from-now to a "Mar 2027" label, anchored at the current month. */
export function monthsFromNow(months: number, from: Date = new Date()): string {
  const date = new Date(
    from.getFullYear(),
    from.getMonth() + Math.round(months),
    1,
  );
  return date.toLocaleDateString("en-US", { month: "short", year: "numeric" });
}

const METRIC_LABELS: Record<string, string> = {
  "run-1.5mi": "1.5-mile run",
  "run-2mi": "2-mile run",
  "run-3200m": "3200 m run",
  "run-5mi": "5-mile run",
  "run-10mi": "10-mile run",
  "ruck-12mi": "12-mile ruck",
  "ruck-12mi-45lb": "12-mile ruck at 45 lb",
  "ruck-12mi-35lb": "12-mile ruck at 35 lb",
  "pull-ups": "Pull-ups",
  "hand-release-push-ups": "Hand-release push-ups",
  "push-ups": "Push-ups",
  "sit-ups": "Sit-ups",
  plank: "Plank",
  "deadlift-3rm-bw": "Deadlift 3RM to bodyweight",
  "front-squat-3rm-bw": "Front squat 3RM to bodyweight",
  "deadlift-3rm-lb": "Deadlift 3RM",
  "aft-total": "AFT total",
  "aft-lowest-event": "Lowest AFT event",
  "body-fat": "Body fat",
  "aet-pace": "Aerobic-threshold pace",
  "back-squat-5rm-lb": "Back squat 5RM",
  "farmer-carry-1.5bw-m": "Farmer's carry at 1.5× bodyweight",
  "bodyweight-lb": "Bodyweight",
  "bench-1rm-bw": "Bench press to bodyweight",
  "front-squat-1rm-bw": "Front squat to bodyweight",
};

/**
 * A readiness value in the unit its requirement is stated in. Loads and
 * lifts are shown in both pounds and kilograms: the standards are written
 * in pounds and the log keeps kilograms.
 */
export function formatRequirement(unit: string, value: number): string {
  switch (unit) {
    case "s":
      return formatSeconds(value);
    case "s/mi":
      return `${formatSeconds(value)}/mile`;
    case "reps":
      return `${Math.round(value)} reps`;
    case "xbw":
      return `${value.toFixed(2)}× bodyweight`;
    case "lb":
      return `${Math.round(value)} lb (${Math.round(lbToKg(value))} kg)`;
    case "pts":
      return `${Math.round(value)} pts`;
    case "%":
      return `${Number(value.toFixed(1))}%`;
    case "m":
      return `${Math.round(value)} m`;
    default:
      return String(Number(value.toFixed(2)));
  }
}

/** A load in both units, for a ruck that was carried in one of them. */
export function formatLoad(loadKg: number): string {
  return `${Math.round(kgToLb(loadKg))} lb (${Number(loadKg.toFixed(1))} kg)`;
}

export function metricLabel(metric: string): string {
  return METRIC_LABELS[metric] ?? metric;
}

const MILE_METERS = 1609.344;

/** Distance units an athlete actually types, and what one of each is in meters. */
export const DISTANCE_UNITS = {
  mi: MILE_METERS,
  km: 1000,
  m: 1,
} as const;

export type DistanceUnit = keyof typeof DISTANCE_UNITS;

export function toMeters(value: number, unit: DistanceUnit): number {
  return value * DISTANCE_UNITS[unit];
}

export function fromMeters(meters: number, unit: DistanceUnit): number {
  return meters / DISTANCE_UNITS[unit];
}

/**
 * Meters as the unit the distance was probably meant in: whole and half miles
 * read as miles, round kilometers as kilometers, anything else as meters.
 */
export function formatDistance(meters: number): string {
  const miles = meters / MILE_METERS;
  if (Math.abs(miles * 2 - Math.round(miles * 2)) < 0.002 && miles >= 0.5) {
    return `${Number(miles.toFixed(2))} mi`;
  }
  const km = meters / 1000;
  if (Math.abs(km - Math.round(km)) < 0.002) {
    return `${Math.round(km)} km`;
  }
  return `${Math.round(meters)} m`;
}

/**
 * "12:15", "1:02:30" or "735" to seconds; null when it is not a time. Typed
 * input rather than a dropdown means parsing it properly is the price.
 */
export function parseClock(text: string): number | null {
  const trimmed = text.trim();
  if (trimmed === "") return null;

  const parts = trimmed.split(":");
  if (parts.length > 3) return null;

  let seconds = 0;
  for (const part of parts) {
    if (!/^\d*\.?\d+$/.test(part.trim())) return null;
    seconds = seconds * 60 + Number(part);
  }

  return Number.isFinite(seconds) && seconds > 0 ? seconds : null;
}

/** Seconds per kilometer expressed per mile, for a runner who thinks in miles. */
export function perMile(secPerKm: number): number {
  return secPerKm * (MILE_METERS / 1000);
}

/** A months-from-now count as a date, for a deadline the athlete set by date. */
export function monthsUntil(isoDate: string, from: Date = new Date()): number {
  const target = new Date(`${isoDate}T00:00:00`);
  return (target.getTime() - from.getTime()) / (1000 * 60 * 60 * 24 * 30.4375);
}

/** An ISO date this many months out, for a deadline the athlete set by duration. */
export function dateInMonths(months: number, from: Date = new Date()): string {
  const date = new Date(from);
  date.setMonth(date.getMonth() + Math.round(months));
  return date.toISOString().slice(0, 10);
}

/** A probability as a percentage, honest about the small ones. */
export function formatChance(probability: number): string {
  if (probability >= 0.995) return ">99%";
  if (probability > 0 && probability < 0.01) return "<1%";
  return `${Math.round(probability * 100)}%`;
}

/** A stable goal key for a distance the athlete named themselves. */
export function goalKey(distanceMeters: number): string {
  return `run-${Math.round(distanceMeters)}m`;
}

/**
 * The week a forecast assumes, in Neb's words: running, lifting, and the other
 * cardio from the log, with what that cardio counts as (Neb, 2026-12-22).
 */
export function weekText(
  runningHours: number,
  liftingHours: number,
  cardio: CardioWeek[] | undefined,
): string {
  const machines = (cardio ?? []).filter((c) => c.hours >= 0.05);
  const run = `${runningHours.toFixed(1)} h/week of running`;
  const lift = `${liftingHours.toFixed(1)} h of lifting`;
  if (machines.length === 0) return `At ${run} and ${lift}`;
  const total = machines.reduce((sum, c) => sum + c.hours, 0);
  const counted = machines.reduce((sum, c) => sum + c.runningHours, 0);
  const parts = machines
    .map((c) => `${c.hours.toFixed(1)} h ${c.label}`)
    .join(", ");
  return `At ${run}, ${lift}, and ${total.toFixed(1)} h of other cardio (${parts}, counted as ${counted.toFixed(1)} h of running)`;
}
