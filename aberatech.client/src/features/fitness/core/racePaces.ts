import { ApiError, type Citation, type Step } from "./api";

// The race paces table's client. It lives apart from api.ts, which the
// site's entry script carries, so it loads with the card that uses it.

/**
 * A race's heart rate. "estimated" is worked from the logged max. "above"
 * is a race too short for heart rate to settle. "measured" is what the watch
 * recorded in the race the VDOT comes from.
 */
export interface RaceHeartRate {
  kind: "estimated" | "above" | "measured";
  average: number | null;
  peak: number | null;
}

/** One race distance (Domain/RacePaces.cs). */
export interface RacePaceRow {
  label: string;
  meters: number;
  seconds: number;
  secPerKm: number;
  /** Treadmill speed at the saved incline that costs the same as the flat pace. */
  beltKmh: number;
  percentVo2Max: number;
  nearest: { zone: string; gap: string };
  /** Null when no max heart rate is logged and the watch recorded none. */
  heartRate: RaceHeartRate | null;
  marathon: boolean;
}

export interface RacePaces {
  vdot: number;
  inclinePercent: number;
  maxHeartRate: {
    value: number;
    measuredOn: string | null;
    source: string | null;
  } | null;
  ltSecondsPerKm: number | null;
  ltHr: number | null;
  aetHr: number;
  rows: RacePaceRow[];
  steps: Step[];
  sources: Citation[];
}

/** The table, or a failure the card can show. */
export async function fetchRacePaces(signal?: AbortSignal): Promise<RacePaces> {
  const response = await fetch("/api/fitness/race-paces", { signal });
  if (!response.ok) {
    const text = await response.text().catch(() => "");
    throw new ApiError(
      response.status,
      text || `The race paces answered ${response.status}.`,
    );
  }
  const unreadable = new ApiError(
    502,
    "The race paces answer could not be read.",
  );
  const answer = (await response.json().catch(() => {
    throw unreadable;
  })) as RacePaces;
  if (typeof answer?.vdot !== "number" || !Array.isArray(answer.rows)) {
    throw unreadable;
  }
  return answer;
}
