import { ApiError, type Citation, type Step } from "./api";

// The pace calculator's client. It lives apart from api.ts because the
// site's entry script imports api.ts, and anything added there is paid
// for by every page. On 2026-11-29 these functions put 254 bytes there.
/** One distance's equivalent time, by each model (Domain/PaceCalculator.cs). */
export interface RaceEquivalent {
  label: string;
  meters: number;
  danielsSeconds: number;
  /** Null when no race was entered for Riegel to scale. */
  riegelSeconds: number | null;
  /** Under 1,500 m, where neither model was built to reach. */
  extrapolated: boolean;
}

export interface Equivalents {
  vdot: number;
  races: RaceEquivalent[];
  steps: Step[];
  sources: Citation[];
}

/** One way to run a set of reps: at Interval pace or at Repetition pace. */
export interface IntervalOption {
  zone: "I" | "R";
  name: string;
  fits: boolean;
  whyNot: string | null;
  fastRepSeconds: number;
  slowRepSeconds: number;
  restLowSeconds: number | null;
  restHighSeconds: number | null;
  rest: string;
  sessionMeters: number;
  capMeters: number;
  capBasis: string;
  withinCap: boolean;
  maxReps: number;
}

export interface IntervalTargets {
  vdot: number;
  options: IntervalOption[];
  steps: Step[];
  sources: Citation[];
}

/** A calculator answer, or the server's own sentence about what was wrong. */
async function calculator<T>(
  path: string,
  query: URLSearchParams,
  signal?: AbortSignal,
): Promise<T> {
  const response = await fetch(`/api/fitness/calculator/${path}?${query}`, {
    signal,
  });
  if (!response.ok) {
    const text = response.status === 400 ? await response.text() : "";
    throw new ApiError(
      response.status,
      text || `The calculator answered ${response.status}.`,
    );
  }
  return (await response.json()) as T;
}

/** An answer of the wrong shape is a failure the card can show, never a crash. */
function readable<T>(answer: T, ok: boolean): T {
  if (!ok)
    throw new ApiError(502, "The calculator's answer could not be read.");
  return answer;
}

export function fetchEquivalents(
  input: { distanceMeters: number; seconds: number } | { vdot: number },
  signal?: AbortSignal,
): Promise<Equivalents> {
  const query = new URLSearchParams();
  if ("vdot" in input) {
    query.set("vdot", String(input.vdot));
  } else {
    query.set("distanceMeters", String(input.distanceMeters));
    query.set("seconds", String(input.seconds));
  }
  return calculator<Equivalents>("equivalents", query, signal).then((answer) =>
    readable(
      answer,
      typeof answer?.vdot === "number" && Array.isArray(answer.races),
    ),
  );
}

export function fetchIntervals(
  input: {
    vdot: number;
    repMeters: number;
    reps: number;
    weeklyMeters: number | null;
  },
  signal?: AbortSignal,
): Promise<IntervalTargets> {
  const query = new URLSearchParams({
    vdot: String(input.vdot),
    repMeters: String(input.repMeters),
    reps: String(input.reps),
  });
  if (input.weeklyMeters !== null) {
    query.set("weeklyMeters", String(input.weeklyMeters));
  }
  return calculator<IntervalTargets>("intervals", query, signal).then(
    (answer) =>
      readable(
        answer,
        typeof answer?.vdot === "number" && Array.isArray(answer.options),
      ),
  );
}
