/**
 * The fitness API, typed. Every call is same-origin and cookie-authenticated;
 * a 401 means "show the sign-in button", a 403 means "signed in as the wrong
 * account", and both are states the page renders rather than errors it throws.
 */

import { requestJson } from "../../../site/earlyRequest";
import { fitnessMeUrl } from "../../../site/firstRequests";
import { afterPress } from "./press";

export interface FitnessMe {
  configured: boolean;
  signedIn: boolean;
  hevyApi: boolean;
  /** Whether this deployment has an intervals.icu API key, so the hourly pull is on. */
  intervalsIcu: boolean;
  /** Whether this deployment can read the goals workbook from OneDrive. */
  oneDrive?: boolean;
}

export interface SettingsDto {
  referenceHr: number;
  ltSecondsPerKm: number | null;
  planMinutesPerWeek: number;
  startVdot: number;
  vdotMeasuredOn: string | null;
  currentWeightKg: number | null;
  birthYear: number | null;
  female: boolean | null;
  availableHoursPerWeek: number;
  sustainedWeeklyHours: number | null;
  pastPeakDistanceMeters: number | null;
  pastPeakSeconds: number | null;
  pastPeakYear: number | null;
  pastPeakWeightKg: number | null;
  goalWeightKg: number | null;
  /** Height in centimeters, for the fat-free mass index. */
  heightCm?: number | null;
  /** The clamp the server applies, so the page can offer the range it honours. */
  maxWeightAdjustmentFraction: number;
  homeAltitudeMeters: number;
  /** The lactate-threshold heart rate, when a test has set it. */
  ltHr: number | null;
  /** The incline treadmill runs are set to, in percent, from treadmillGradeSince on. */
  treadmillGradePercent?: number | null;
  /** yyyy-mm-dd: the first day treadmill runs were at that incline. */
  treadmillGradeSince?: string | null;
  /** The first day of the stated weight plan, and its loss in kilograms a week. */
  weightPlanStartedOn?: string | null;
  weightPlanKgPerWeek?: number | null;
  /** The race the anchor VDOT was scored from, when one was given. */
  anchorDistanceMeters?: number | null;
  anchorSeconds?: number | null;
}

/** Where the projections start, and the test that set it. */
export interface AnchorInfo {
  vdot: number;
  on: string | null;
  kind: "Recording" | "Entered" | "Aft2Mile" | "TypedVdot" | "Default";
  name: string | null;
  distanceMeters: number | null;
  seconds: number | null;
  altitudeMeters: number | null;
  /** True for an AFT 2-mile: run tired, so fitness is at least this. */
  floor: boolean;
  why: string;
  /** The recorded activity on intervals.icu or Garmin Connect, when it is one. */
  link?: string | null;
}

/** A race, time trial, or AFT 2-mile, scored at the altitude it was run. */
export interface EffortInfo {
  id: string | null;
  kind: "Recording" | "Entered" | "Aft2Mile";
  date: string;
  name: string;
  distanceMeters: number;
  seconds: number;
  altitudeMeters: number;
  vdot: number;
  isAnchor: boolean;
  removable: boolean;
  note: string | null;
}

/** A recording named as a test whose time could not be read. */
export interface SkippedTestInfo {
  activityId: string;
  date: string;
  name: string;
  reason: string;
}

export interface PlaceInfo {
  id: string;
  since: string | null;
  place: string;
  altitudeMeters: number;
  current: boolean;
}

export interface SettingsUpdate {
  referenceHr: number;
  ltSecondsPerKm: number | null;
  planMinutesPerWeek: number;
  startVdot: number;
  vdotMeasuredOn: string | null;
  birthYear: number | null;
  female: boolean | null;
  availableHoursPerWeek: number;
  sustainedWeeklyHours: number | null;
  pastPeakDistanceMeters: number | null;
  pastPeakSeconds: number | null;
  pastPeakYear: number | null;
  pastPeakWeightKg: number | null;
  goalWeightKg: number | null;
  /** Height in centimeters, for the fat-free mass index. */
  heightCm?: number | null;
  homeAltitudeMeters: number;
  anchorDistanceMeters: number | null;
  anchorSeconds: number | null;
  ltHr: number | null;
  treadmillGradePercent: number | null;
  treadmillGradeSince: string | null;
  weightPlanStartedOn: string | null;
  weightPlanKgPerWeek: number | null;
  disabledFactors?: string[];
}

export interface AerobicPoint {
  month: string;
  medianSecPerKm: number;
  runs: number;
  /** How many of the month's runs were on a treadmill. */
  indoorRuns: number;
  /** How many of them were on an incline, read at their flat-equivalent pace. */
  gradedRuns?: number;
}

/** A field test the log turned out to contain: an AeT (MAF / drift) run or a threshold time trial. */
export interface FieldTest {
  kind: "aet" | "threshold";
  activityId: string;
  date: string;
  secPerKm: number;
  averageHr: number;
  /** Pace-to-heart-rate decoupling between the halves, when laps allowed it. */
  driftPercent: number | null;
  indoor: boolean;
  evidence: string;
}

/** What the latest tests say the profile's thresholds should read. */
export interface ThresholdSuggestion {
  aetHr: number | null;
  ltHr: number | null;
  ltSecPerKm: number | null;
  reason: string;
  basis: string;
}

export interface WeekVolume {
  weekStart: string;
  minutes: number;
}

/** Endurance minutes on one day; the series ends today and has no gaps. */
export interface DayVolume {
  date: string;
  minutes: number;
}

export interface E1RmPoint {
  date: string;
  exercise: string;
  e1RmKg: number;
}

export interface Highlight {
  kind: string;
  headline: string;
  evidence: string;
  positive: boolean;
}

/** The time of one repeat distance at a pace band's two ends. */
export interface RepeatTime {
  meters: number;
  fastSeconds: number;
  slowSeconds: number;
}

export interface TrainingPace {
  zone: string;
  name: string;
  purpose: string;
  fastSecPerKm: number;
  slowSecPerKm: number;
  /**
   * Treadmill km/h at the incline on file, slower end first. The server
   * converts, by the function the plan's steps come from.
   */
  kmhLow: number;
  kmhHigh: number;
  /** The time of each repeat distance. Sent for Repetition only. */
  repeats?: RepeatTime[] | null;
}

/** One line of the arithmetic behind a number the page shows. */
export interface Step {
  label: string;
  expression: string;
  value: string;
  citationId: string | null;
}

export type Zone = "Easy" | "Threshold" | "Interval" | "Strength";

export interface ZoneHours {
  zone: Zone;
  hours: number;
  strain: number;
  marginalVdotPerHour: number;
}

/** A training week, by intensity. */
export interface Dose {
  easyHours: number;
  thresholdHours: number;
  intervalHours: number;
  strengthHours: number;
  runningHours: number;
  strain: number;
  easyShare: number;
  zones: ZoneHours[];
}

/** One day's training load, in easy-hour equivalents. */
export interface DailyLoad {
  date: string;
  load: number;
  impact: boolean;
}

/** How the recent load is being carried: ratio, monotony, streak. */
export interface Durability {
  acuteLoad: number;
  chronicLoad: number;
  acwr: number | null;
  monotony: number | null;
  weeklyStrain: number | null;
  impactStreakDays: number;
  restDaysLast7: number;
  daysOfLog: number;
  days: DailyLoad[];
  steps: Step[];
}

/** One rate carried to the goal weight. `on` is null when it never gets there. */
export interface WeightPath {
  name: string;
  kgPerWeek: number;
  on: string | null;
  /** The two-in-three range, on the expected rate alone. */
  earliest: string | null;
  latest: string | null;
}

/** The weigh-ins since the plan began and the day the goal weight is reached. */
export interface WeightTrajectory {
  reading: string;
  notes: string[];
  goalKg: number;
  /** Where every path starts. Null with no weigh-in since the plan began. */
  levelOn: string | null;
  levelKg: number | null;
  weighIns: { date: string; kg: number }[];
  paths: WeightPath[];
  steps: Step[];
}

/** What Lose It says he eats against its budget. */
export interface Calories {
  reading: string;
  notes: string[];
  steps: Step[];
}

/** The findings as one line and as a page of text. */
export interface Digest {
  date: string;
  bottomLine: string;
  text: string;
  lines: string[];
}

/** A day's calorie budget as Lose It set it. */
export interface CalorieBudget {
  kcal: number;
  /** The day the budget was for, as 2026-06-12. */
  on: string;
}

export interface Summary {
  digest: Digest | null;
  /** Null when no Lose It plan is on the profile. */
  calories?: Calories | null;
  /** The newest calorie budget read from Lose It, and the day it was for. */
  budget?: CalorieBudget | null;
  /** Null when no weight plan is on the profile. */
  weight?: WeightTrajectory | null;
  settings: SettingsDto;
  aerobicTrend: AerobicPoint[];
  weeklyVolume: WeekVolume[];
  dailyVolume: DayVolume[];
  anchor?: AnchorInfo | null;
  efforts?: EffortInfo[];
  skippedTests?: SkippedTestInfo[];
  places?: PlaceInfo[];
  strengthTrend: E1RmPoint[];
  highlights: Highlight[];
  trainingPaces: TrainingPace[];
  measuredDose: Dose;
  measuredDoseSteps: Step[];
  deficiencySpread: number | null;
  activityCount: number;
  readiness: Readiness;
  fieldTests: FieldTest[];
  thresholdSuggestion: ThresholdSuggestion | null;
  durability: Durability;
}

/** A projected fitness with the interval around it. */
export interface ProjectionPoint {
  months: number;
  vdot: number;
  low: number;
  high: number;
  standardDeviation: number;
}

export interface RaceTime {
  distanceMeters: number;
  seconds: number;
  fastSeconds: number;
  slowSeconds: number;
}

export interface Checkpoint {
  months: number;
  vdot: number;
  low: number;
  high: number;
  races: RaceTime[];
}

export interface Fit {
  startVdot: number;
  ratePerMonth: number;
  rateLow: number;
  rateHigh: number;
  responsiveness: number;
  responsivenessLow: number;
  responsivenessHigh: number;
  residualSd: number;
  rSquared: number;
  observations: number;
  dataWeight: number;
  steps: Step[];
  /** How many observations are races or time trials. */
  timeTrials: number;
  ratePrior: PriorShift | null;
  responsivenessPrior: PriorShift | null;
  evidence: EvidenceWindow | null;
}

/** A parameter's starting belief, and whether the data has moved it. */
export interface PriorShift {
  priorMean: number;
  priorSd: number;
  moved: boolean;
}

/** A race or time trial the fit reads, scored at sea level. */
export interface EvidenceTest {
  date: string;
  name: string;
  distanceMeters: number;
  seconds: number;
  altitudeMeters: number;
  vdot: number;
}

/** Which history counts as evidence of how you respond to training. */
export interface EvidenceWindow {
  since: string | null;
  startTest: string | null;
  why: string;
  breakDays: number;
  tests: EvidenceTest[];
  months: { month: string; runs: number; counts: boolean; why: string }[];
}

export interface GoalOutlook {
  metric: string;
  label: string;
  distanceMeters: number;
  targetValue: number;
  targetVdot: number;
  targetDate: string;
  monthsAway: number;
  monthsToReach: number | null;
  probability: number;
  verdict: string;
  headline: string;
}

export interface RealityCheck {
  measuredPacePercent: number | null;
  measuredOverDays: number;
  modelPacePercentNext90Days: number;
}

export interface Prediction {
  plan: Dose;
  measured: Dose;
  effective: Dose;
  ceiling: number;
  hourPrice: number;
  strainPrice: number;
  rampMonths: number;
  startVdot: number;
  weightAdjustedStartVdot: number;
  reclaimVdot: number | null;
  altitudePenaltyPercent: number;
  curve: ProjectionPoint[];
  checkpoints: Checkpoint[];
  goals: GoalOutlook[];
  fit: Fit;
  realityCheck: RealityCheck;
  steps: Step[];
  assumptions: string[];
}

export interface Prescription {
  dose: Dose;
  hourPrice: number;
  strainPrice: number;
  rampMonths: number;
  weeklyMiles: number | null;
}

export type Verdict =
  | "AlreadyThere"
  | "PastTheWorldRecord"
  | "PastTheAgeGradedRecord"
  | "PastAnyTrainingCeiling"
  | "NotByThatDate"
  | "MoreHoursThanYouHave"
  | "Reachable";

/** Everything the engine can say about one goal. */
export interface Feasibility {
  verdict: Verdict;
  headline: string;
  detail: string;
  bindingConstraint: string;
  distanceMeters: number;
  targetSeconds: number;
  monthsAvailable: number;
  targetVdot: number;
  startVdot: number;
  grade: number;
  gradeBand: string;
  recordEquivalentSeconds: number;
  recordHolder: string;
  ceilingReachable: number | null;
  prescription: Prescription | null;
  monthsAtHoursAvailable: number | null;
  earliestMonths: number | null;
  probabilityByDate: number;
  monthsForEvenOdds: number | null;
  achievableSecondsByDate: number | null;
  steps: Step[];
}

export interface Citation {
  id: string;
  claim: string;
  who: string;
  work: string;
  year: number;
  url: string | null;
}

export interface ActivityRow {
  id: string;
  source: string;
  startedAt: string;
  sport: string;
  name: string;
  distanceMeters: number | null;
  durationSeconds: number;
  averageHr: number | null;
  /** The dry load on a ruck, in kilograms; null when nothing recorded it. */
  loadKg: number | null;
}

/**
 * A failed call, with the status kept.
 *
 * Without it every failure looked the same to the page, and a session that had
 * simply expired was reported as the server being down.
 */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    message: string,
  ) {
    super(message);
    this.name = "ApiError";
  }

  /** Signed out, or signed in as someone this data is not for. */
  get needsSignIn(): boolean {
    return this.status === 401 || this.status === 403;
  }
}

async function get<T>(url: string, signal?: AbortSignal): Promise<T> {
  const response = await fetch(url, { signal });
  if (!response.ok) {
    throw new ApiError(response.status, `${url} answered ${response.status}`);
  }
  const body = (await response.json()) as T;
  await afterPress();
  return body;
}

/** The console's first question, which the head asks first (site/earlyRequest.ts). */
export { fitnessMeUrl };

export async function fetchMe(): Promise<FitnessMe> {
  const response = await requestJson(fitnessMeUrl);
  if (!response.ok) {
    throw new ApiError(
      response.status,
      `${fitnessMeUrl} answered ${response.status}`,
    );
  }
  return (await response.json()) as FitnessMe;
}

export const fetchSummary = () => get<Summary>("/api/fitness/summary");

export const fetchCitations = () => get<Citation[]>("/api/fitness/citations");

/** A part of the forecast the athlete can turn off, and whether it is on. */
export interface ModelFactor {
  id: string;
  name: string;
  effect: string;
  whenOff: string;
  source: string;
  sourceUrl: string | null;
  on: boolean;
  /** What the factor is and why, a paragraph each, with the work each rests on. */
  about?: FactorNote[] | null;
  /** The factor on the athlete's own record. */
  steps?: FactorRow[] | null;
  /** Where the factor's levels sit in the study behind it. */
  scale?: FactorRow[] | null;
}

export interface FactorNote {
  text: string;
  source: string | null;
  sourceUrl: string | null;
}

export interface FactorRow {
  label: string;
  expression: string;
  value: string;
  source: string | null;
  sourceUrl: string | null;
}

export const fetchFactors = () => get<ModelFactor[]>("/api/fitness/factors");

/** The newest rows, and how many there are in total. */
export interface ActivityPage {
  activities: ActivityRow[];
  total: number;
  limit: number;
}

export const fetchActivities = () =>
  get<ActivityPage>("/api/fitness/activities");

/** Take one row back out, for when a file brought in something wrong. */
export async function deleteActivity(id: string): Promise<void> {
  const response = await fetch(`/api/fitness/activities/${id}`, {
    method: "DELETE",
  });
  // A sync can take a row out first. It is gone either way.
  if (!response.ok && response.status !== 404) {
    throw new ApiError(response.status, await response.text());
  }
}

/** A plan stated by zone, or a total the model is asked to split itself. */
export interface PlanRequest {
  weeklyHours?: number;
  easyHours?: number;
  thresholdHours?: number;
  intervalHours?: number;
  strengthHours?: number;
}

export function fetchPrediction(
  plan: PlanRequest,
  compliance: number,
  targetWeightKg: number | null,
  distances: number[],
  horizons: number[],
  signal?: AbortSignal,
): Promise<Prediction> {
  const query = new URLSearchParams({ compliance: String(compliance) });
  for (const [key, value] of Object.entries(plan)) {
    if (value !== undefined) {
      query.set(key, String(value));
    }
  }
  if (targetWeightKg !== null) {
    query.set("targetWeightKg", String(targetWeightKg));
  }
  if (distances.length > 0) {
    query.set("distances", distances.join(","));
  }
  if (horizons.length > 0) {
    query.set("horizons", horizons.join(","));
  }
  return get<Prediction>(`/api/fitness/predictions?${query}`, signal);
}

export function fetchFeasibility(
  distanceMeters: number,
  targetSeconds: number,
  monthsAvailable: number,
  availableHours: number,
): Promise<Feasibility> {
  const query = new URLSearchParams({
    distanceMeters: String(distanceMeters),
    targetSeconds: String(targetSeconds),
    monthsAvailable: String(monthsAvailable),
    availableHours: String(availableHours),
  });
  return get<Feasibility>(`/api/fitness/predictions/goal?${query}`);
}

export async function saveGoal(goal: {
  metric: string;
  targetValue: number;
  targetDate: string;
  distanceMeters?: number | null;
  label: string;
}): Promise<void> {
  const response = await fetch("/api/fitness/goals", {
    method: "PUT",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(goal),
  });
  if (!response.ok) {
    throw new ApiError(response.status, await response.text());
  }
}

/** Why a goal was not saved into the workbook. */
export class WorkbookSaveError extends Error {
  constructor(
    message: string,
    /** The grant only reads: connect OneDrive again. */
    readonly needsGrant: boolean,
  ) {
    super(message);
    this.name = "WorkbookSaveError";
  }
}

/**
 * Saves one goal into the goals workbook, the one copy of the goals. The
 * value is in the row's unit, seconds for times.
 */
export async function saveWorkbookGoal(
  row: number,
  value: number,
): Promise<void> {
  const response = await fetch(`/api/fitness/goals/workbook/${row}`, {
    method: "PUT",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ value }),
  });
  if (response.ok) return;
  if (response.status === 409) {
    const body = (await response.json().catch(() => null)) as {
      error?: string;
      needsGrant?: boolean;
    } | null;
    throw new WorkbookSaveError(
      body?.error ?? "The goal was not saved.",
      body?.needsGrant ?? false,
    );
  }
  throw new ApiError(response.status, await response.text());
}

export async function deleteGoal(metric: string): Promise<void> {
  const response = await fetch(
    `/api/fitness/goals/${encodeURIComponent(metric)}`,
    { method: "DELETE" },
  );
  if (!response.ok) {
    throw new ApiError(response.status, await response.text());
  }
}

/**
 * Any file these services hand out. The server decides what it was (see
 * Ingest/Import.cs), so the page never asks which button a download belongs to.
 */
export interface ImportOutcome {
  kind: string;
  parsed: number;
  added: number;
  /** Already described better by an export, so not stored again. */
  skipped: number;
  /** Wall-clock copies replaced by an export's account of the same session. */
  superseded: number;
}

export async function uploadFile(file: File): Promise<ImportOutcome> {
  const response = await fetch("/api/fitness/import", {
    method: "POST",
    body: file,
  });
  if (!response.ok) {
    throw new ApiError(response.status, await response.text());
  }
  return (await response.json()) as ImportOutcome;
}

/** Where one automatic source stands. */
export interface SourceStatus {
  configured: boolean;
  connected: boolean;
  lastRunAt: string | null;
  lastSyncedAt: string | null;
  lastOutcome: string | null;
}

export interface IngestStatus {
  hevy: SourceStatus;
  intervalsIcu: SourceStatus;
  /** Weigh-ins the iPhone app sends from Apple Health. */
  appleHealth: SourceStatus;
  /** The Withings scale, read by the dev box at most once a day. */
  withings?: SourceStatus;
  /** Lose It's weight plan, read by the dev box from Lose It's export. */
  loseIt?: SourceStatus | null;
  /** Each day's food the iPhone app sends from Apple Health. */
  appleHealthFood?: SourceStatus | null;
}

export const fetchIngestStatus = () => get<IngestStatus>("/api/fitness/ingest");

async function runSync(
  url: string,
): Promise<{ fetched: number; added: number }> {
  const response = await fetch(url, { method: "POST" });
  if (!response.ok) {
    throw new ApiError(response.status, await response.text());
  }
  return (await response.json()) as { fetched: number; added: number };
}

export const syncHevy = () => runSync("/api/fitness/ingest/hevy/sync");

export const syncIntervalsIcu = () =>
  runSync("/api/fitness/ingest/intervals-icu/sync");

/** One logged DXA scan. */
export interface DxaScan {
  id: string;
  date: string;
  bodyFatPercent: number;
  /** The total mass the scan measured, in kg. Null for a scan logged without it. */
  weightKg?: number | null;
}

/** DXA minus the scale on the scan morning, added to every scale reading. */
export interface BodyFatOffset {
  scanDate: string;
  dxaPercent: number;
  scaleDate: string;
  scalePercent: number;
  points: number;
}

export interface BodyFatCalibration {
  scans: DxaScan[];
  offset: BodyFatOffset | null;
}

export const fetchBodyFatCalibration = () =>
  get<BodyFatCalibration>("/api/fitness/body-fat-calibration");

export async function logDxaScan(
  date: string,
  bodyFatPercent: number,
  weightKg: number | null = null,
): Promise<void> {
  const response = await fetch("/api/fitness/dxa-scans", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ date, bodyFatPercent, weightKg }),
  });
  if (!response.ok) {
    throw new ApiError(response.status, await response.text());
  }
}

export async function deleteDxaScan(id: string): Promise<void> {
  const response = await fetch(`/api/fitness/dxa-scans/${id}`, {
    method: "DELETE",
  });
  if (!response.ok) {
    throw new ApiError(response.status, await response.text());
  }
}

/** One measured resting metabolic rate. */
export interface RestingRate {
  id: string;
  date: string;
  kcalPerDay: number;
}

export const fetchRestingRates = () =>
  get<RestingRate[]>("/api/fitness/resting-rates");

export async function logRestingRate(
  date: string,
  kcalPerDay: number,
): Promise<void> {
  const response = await fetch("/api/fitness/resting-rates", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ date, kcalPerDay }),
  });
  if (!response.ok) {
    throw new ApiError(response.status, await response.text());
  }
}

export async function deleteRestingRate(id: string): Promise<void> {
  const response = await fetch(`/api/fitness/resting-rates/${id}`, {
    method: "DELETE",
  });
  if (!response.ok) {
    throw new ApiError(response.status, await response.text());
  }
}

/** Sets only the running hours a week the Goals forecasts assume. */
export async function saveAvailableHours(hours: number): Promise<void> {
  const response = await fetch("/api/fitness/settings/available-hours", {
    method: "PUT",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ hours }),
  });
  if (!response.ok) {
    throw new ApiError(response.status, await response.text());
  }
}

/** Sets only the date the secondary goals are due; null returns to the sheet's column F year. */
export async function saveGoalsDue(dueOn: string | null): Promise<void> {
  const response = await fetch("/api/fitness/settings/goals-due", {
    method: "PUT",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ dueOn }),
  });
  if (!response.ok) {
    throw new ApiError(response.status, await response.text());
  }
}

/**
 * Saves only the named settings. Every other value stays as the server
 * holds it, so a card with an old copy of the page never writes it back.
 */
export async function saveSettings(
  update: Partial<SettingsUpdate>,
): Promise<void> {
  const response = await fetch("/api/fitness/settings", {
    method: "PATCH",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(update),
  });
  if (!response.ok) {
    throw new ApiError(response.status, await response.text());
  }
}

export async function saveBodyMetric(
  date: string,
  weightKg: number,
  bodyFatPercent: number | null,
): Promise<void> {
  const response = await fetch("/api/fitness/body-metrics", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ date, weightKg, bodyFatPercent }),
  });
  if (!response.ok) {
    throw new ApiError(response.status, await response.text());
  }
}

/** The five levers a what-if can hold or solve for. */
export type FactorName =
  "WeeklyHours" | "Compliance" | "RaceMassKg" | "StrengthHours" | "Months";

export interface ScenarioRequest {
  distanceMeters: number;
  months: number;
  weeklyHours: number;
  compliance: number;
  raceMassKg: number | null;
  strengthHours: number;
  /** The week you say you are starting from; null means start on the plan. */
  startHours: number | null;
  /** Fractional weekly build-up. Zero projects the plan as written. */
  rampPerWeek: number;
}

/** An answer as a distribution, which is the only honest shape for one. */
export interface SpreadValue {
  median: number;
  low: number;
  high: number;
  /** Share of the posterior in which nothing reaches the target. */
  impossible: number;
  /** Share in which the factor needs no change at all. */
  alreadyMet: number;
}

export interface Sensitivity {
  factor: FactorName;
  label: string;
  value: number;
  elasticity: number;
  perUnitSeconds: number;
  lowValue: number;
  highValue: number;
  lowSeconds: number;
  highSeconds: number;
  swing: number;
}

export interface ModelParameter {
  name: string;
  median: number;
  low: number;
  high: number;
  unit: string;
}

export interface ModelCard {
  parameters: ModelParameter[];
  acceptanceRate: number;
  rHat: number;
  effectiveSampleSize: number;
  converged: boolean;
  observations: number;
  timeTrials: number;
  draws: number;
  steps: Step[];
}

/** A machine's weekly hours from the log, and the running they count as. */
export interface CardioWeek {
  sport: string;
  label: string;
  hours: number;
  runningHours: number;
}

export interface SolveResult {
  predicted: SpreadValue;
  solveFor: FactorName | null;
  solved: SpreadValue | null;
  probability: number | null;
  sensitivities: Sensitivity[];
  fan: ProjectionPoint[];
  model: ModelCard;
  steps: Step[];
  /** The bike, air bike, ski erg, and rower that ride along with the week. */
  cardio?: CardioWeek[];
}

export interface SurfaceResult {
  across: FactorName;
  down: FactorName;
  acrossValues: number[];
  downValues: number[];
  seconds: number[][];
  targetSeconds: number | null;
}

export interface Measurement {
  atMonths: number;
  kind: "TimeTrial" | "NormalizedPace";
  widthBeforeSeconds: number;
  widthAfterSeconds: number;
  reduction: number;
}

export interface MeasurePlan {
  options: Measurement[];
  steps: Step[];
}

async function post<T>(
  url: string,
  body: unknown,
  signal?: AbortSignal,
): Promise<T> {
  const response = await fetch(url, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
    signal,
  });
  if (!response.ok) {
    throw new Error(`${url} answered ${response.status}`);
  }
  return (await response.json()) as T;
}

export const fetchModel = () => get<ModelCard>("/api/fitness/model");

export function solve(
  scenario: ScenarioRequest,
  solveFor: FactorName | null,
  targetSeconds: number | null,
  signal?: AbortSignal,
): Promise<SolveResult> {
  return post<SolveResult>(
    "/api/fitness/solve",
    { scenario, solveFor, targetSeconds },
    signal,
  ).then((result) => ({
    ...result,
    predicted: finiteSpread(result.predicted),
    solved: result.solved ? finiteSpread(result.solved) : null,
  }));
}

/** The server sends null where no draw has an answer. The page reads that as NaN. */
function finiteSpread(spread: SpreadValue): SpreadValue {
  const read = (value: number | null) => (value === null ? Number.NaN : value);
  return {
    ...spread,
    median: read(spread.median as number | null),
    low: read(spread.low as number | null),
    high: read(spread.high as number | null),
  };
}

export function fetchSurface(
  scenario: ScenarioRequest,
  across: FactorName,
  down: FactorName,
  targetSeconds: number | null,
  signal?: AbortSignal,
): Promise<SurfaceResult> {
  return post<SurfaceResult>(
    "/api/fitness/surface",
    { scenario, across, down, targetSeconds },
    signal,
  );
}

export const fetchMeasurementPlan = (
  scenario: ScenarioRequest,
  signal?: AbortSignal,
) => post<MeasurePlan>("/api/fitness/measure", scenario, signal);

/** A prediction written down before the fact, and how it turned out. */
export interface LockedPrediction {
  id: string;
  madeOn: string;
  targetDate: string;
  distanceMeters: number;
  predictedSeconds: number;
  predictedFastSeconds: number;
  predictedSlowSeconds: number;
  weeklyHours: number;
  compliance: number;
  raceMassKg: number | null;
  actualSeconds: number | null;
  note: string | null;
  status: "pending" | "due" | "scored";
  /** Positive means the day came out slower than predicted. */
  errorSeconds: number | null;
  insideInterval: boolean | null;
}

export const fetchLockedPredictions = () =>
  get<LockedPrediction[]>("/api/fitness/predictions/locked");

export async function lockPrediction(body: {
  targetDate: string;
  distanceMeters: number;
  predictedSeconds: number;
  predictedFastSeconds: number;
  predictedSlowSeconds: number;
  weeklyHours: number;
  compliance: number;
  raceMassKg: number | null;
  note: string | null;
}): Promise<void> {
  const response = await fetch("/api/fitness/predictions/locked", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
  });
  if (!response.ok) throw new Error(await response.text());
}

export async function scorePrediction(
  id: string,
  actualSeconds: number,
): Promise<void> {
  const response = await fetch(
    `/api/fitness/predictions/locked/${encodeURIComponent(id)}/actual`,
    {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ actualSeconds }),
    },
  );
  if (!response.ok) throw new Error(await response.text());
}

export async function deleteLockedPrediction(id: string): Promise<void> {
  const response = await fetch(
    `/api/fitness/predictions/locked/${encodeURIComponent(id)}`,
    { method: "DELETE" },
  );
  if (!response.ok) throw new Error(await response.text());
}

/** The athlete's standing on one metric, and where the number came from. */
export interface Standing {
  metric: string;
  value: number;
  basis: "Measured" | "Modeled" | "Training";
  evidence: string;
  /** The measurement date, or the newest data a modeled value used. */
  on: string | null;
  /** Where the data came from: Garmin, Hevy, a test entered on the Log tab. */
  source?: string | null;
  /** The model behind a modeled value, with its author and year. */
  model?: string | null;
}

export interface RuckPoint {
  month: string;
  medianSecPerKm: number;
  rucks: number;
}

export interface RuckMarch {
  date: string;
  distanceMeters: number;
  seconds: number;
  loadKg: number;
  averageHr: number | null;
  impliedVdot: number | null;
}

export interface RuckReport {
  referenceLoadKg: number;
  ruckEfficiency: number;
  trend: RuckPoint[];
  marches: RuckMarch[];
  predictedTwelveMileAt45Seconds: number | null;
  predictedTwelveMileAt35Seconds: number | null;
  rucksWithoutLoad: number;
  steps: Step[];
}

export interface BestSet {
  date: string;
  metric: string;
  value: number;
}

export interface CalisthenicsReport {
  latest: BestSet[];
  history: BestSet[];
}

export interface BodyPoint {
  date: string;
  weightKg: number;
  bodyFatPercent: number | null;
  leanMassKg: number | null;
}

export interface BodyReport {
  points: BodyPoint[];
  latestBodyFatPercent: number | null;
  latestLeanMassKg: number | null;
  cohortRateByBodyFat: number | null;
  cohortRateByLeanMass: number | null;
  /** Where the newest body fat number came from, and any DXA correction. */
  latestBodyFatTag?: BodyFatTag | null;
  /** The newest DXA scan, the source of truth for body fat. */
  latestDxa?: DxaReading | null;
}

export interface BodyFatTag {
  /** "scale-corrected", "scale" (no DXA to correct it), or "logged". */
  kind: string;
  label: string;
  scaleSource: string | null;
  rawPercent: number | null;
  offsetPoints: number | null;
  dxaDate: string | null;
}

export interface DxaReading {
  date: string;
  bodyFatPercent: number;
  /** The weight logged within two days of the scan, when there is one. */
  weightKg: number | null;
}

export interface AftEvent {
  event: string;
  name: string;
  raw: number;
  points: number;
}

export interface AftResult {
  id: string;
  date: string;
  deadliftKg: number;
  handReleasePushUps: number;
  sprintDragCarrySeconds: number;
  plankSeconds: number;
  twoMileSeconds: number;
  total: number;
  lowestEvent: number;
  meetsCombatStandard: boolean;
  ageBand: string;
  ageAssumed: boolean;
  events: AftEvent[];
  steps: Step[];
}

/** The readouts behind the goals, as the log has them. */
export interface Readiness {
  ruck: RuckReport;
  calisthenics: CalisthenicsReport;
  body: BodyReport;
  aftResults: AftResult[];
}

export interface AftResultUpdate {
  date: string;
  deadliftKg: number;
  handReleasePushUps: number;
  sprintDragCarrySeconds: number;
  plankSeconds: number;
  twoMileSeconds: number;
}

async function send(
  url: string,
  method: string,
  body: unknown,
): Promise<Response> {
  const response = await fetch(url, {
    method,
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
  });
  if (!response.ok) {
    throw new ApiError(response.status, await response.text());
  }
  return response;
}

/** Record a fitness test; the answer is the test scored on the published tables. */
export async function saveAftResult(
  update: AftResultUpdate,
): Promise<AftResult> {
  const response = await send("/api/fitness/aft", "POST", update);
  return (await response.json()) as AftResult;
}

/** An FBI test as entered: a blank event was not run. */
export interface FbiResultUpdate {
  date: string;
  pullUps: number | null;
  sprint300mSeconds: number | null;
  pushUps: number | null;
  run1_5MileSeconds: number | null;
}

export interface FbiResult extends FbiResultUpdate {
  id: string;
  pullUpPoints: number | null;
  sprintPoints: number | null;
  pushUpPoints: number | null;
  runPoints: number | null;
  total: number;
  eventsRun: number;
}

export async function saveFbiResult(
  update: FbiResultUpdate,
): Promise<FbiResult> {
  const response = await send("/api/fitness/fbi", "POST", update);
  return (await response.json()) as FbiResult;
}

export async function deleteAftResult(id: string): Promise<void> {
  const response = await fetch(`/api/fitness/aft/${encodeURIComponent(id)}`, {
    method: "DELETE",
  });
  if (!response.ok) {
    throw new ApiError(response.status, await response.text());
  }
}

/** The load a ruck was carried at, in kilograms; null clears it. */
export async function saveActivityLoad(
  id: string,
  loadKg: number | null,
): Promise<void> {
  await send(`/api/fitness/activities/${encodeURIComponent(id)}/load`, "PUT", {
    loadKg,
  });
}

/** Where the goals came from, and whether this read worked. */
export interface GoalSource {
  origin: string;
  configured: boolean;
  connected: boolean;
  readAt: string | null;
  modified: string | null;
  error: string | null;
  sheetName: string | null;
  /** Whether a goal changed on the page can be saved into the workbook. */
  canWrite?: boolean;
  /** The workbook's path in OneDrive, or on disk for a local file. */
  path?: string | null;
}

/** The forecast for one goal on its due date, under the week the Plan tab states. */
export interface GoalForecast {
  probability: number | null;
  projected: number | null;
  method: "trajectory" | "progression" | "plan" | "held" | "none";
  evidence: string;
  hoursToReach: number | null;
  /** The date of the newest reading the forecast was made from. */
  dataThrough?: string | null;
  /** What the forecast still needs to be trusted; null when it has enough. */
  needsData?: string | null;
  /** The date of the oldest reading the forecast used. */
  dataFrom?: string | null;
  /** Where those readings came from. */
  sources?: string | null;
  /** The model that made the forecast, with its authors and years. */
  model?: string | null;
  /** The date the forecast was asked about. */
  dueOn?: string | null;
  /** The date the central projection first reaches the goal. */
  reachOn?: string | null;
  /** The date the chance of the goal first reaches 80%. */
  readyOn?: string | null;
  /** The arithmetic, line by line. */
  steps?: Step[] | null;
  /** The middle 80% of the forecast at its date: low and high in the row's unit. */
  low?: number | null;
  high?: number | null;
  /** A lifetime goal's best: the value the week levels off at. */
  plateau?: number | null;
}

/** One essential workbook row, against the log. */
export interface GoalRow {
  row: number;
  label: string;
  /** Null when the console cannot measure the row yet. */
  metric: string | null;
  /** s, s/mi, reps, lb, %, m; empty for a row the console cannot measure. */
  unit: string;
  lowerIsBetter: boolean;
  baseline: number | null;
  baselineText: string | null;
  goal: number | null;
  goalColumn: "F" | "D";
  /** A row in the sheet's "Lifetime goal" group: no due date, so its forecast is read at the lifetime horizon. */
  lifetime?: boolean;
  /** Where the goal comes from when another goal sets it. */
  goalBasis?: string | null;
  /** Its short name, such as 3200 m goal pace. */
  goalBasisLabel?: string | null;
  /** The sheet's own goal, when a pin to the lifetime goal replaced it. */
  sheetGoal?: number | null;
  current: Standing | null;
  met: boolean | null;
  pointsNow: number | null;
  pointsGoal: number | null;
  forecast: GoalForecast | null;
  note: string | null;
  /** Published standards for the same event, each named by its source and level. */
  standards?: GoalStandard[] | null;
  /** Whether the goal can be changed on the page and saved into the workbook. */
  goalEditable?: boolean;
  /** The goal cell's formula, when the sheet works the goal out. */
  goalFormula?: string | null;
}

/** An outside standard: the FBI's or the Army's, at a named level. */
export interface GoalStandard {
  source: string;
  level: string;
  value: number;
  note: string;
  /** The standard as written when the row's unit cannot carry it (250 lb ×5). */
  display?: string | null;
}

/** One group of rows, or a test scored the way its graders score it. */
export interface GoalSection {
  name: string;
  test: "aft" | "fbi" | null;
  pointsNow: number | null;
  pointsGoal: number | null;
  pointsMax: number | null;
  scoringNote: string | null;
  rows: GoalRow[];
}

export interface Goals {
  source: GoalSource;
  dueOn: string | null;
  weeklyHours: number;
  weekBasis: string;
  sections: GoalSection[];
  /** When the server worked the forecasts out, as an ISO instant. */
  modeledAt?: string | null;
  /** The date of the newest workout in the log. */
  workoutsThrough?: string | null;
  /** Where dueOn comes from: settings (set on the Goals tab) or sheet (the column F header year). */
  dueSource?: "settings" | "sheet" | null;
  /** The years a lifetime goal is read over, since it has no due date. */
  lifetimeHorizonYears?: number;
  /** Weight and body fat together, when there is a body fat goal, reading, and weight plan. */
  bodyComposition?: BodyComposition | null;
  /** The weight running goals are raced at and why, with the research caveat when it applies. */
  raceWeightNote?: string | null;
}

/** One weight on the way to the body fat goal. */
export interface BodyCompositionRow {
  weightLb: number;
  /** With 83% of each pound lost as fat (Heymsfield 2014). */
  bodyFat: number;
  /** Keeping all of today's lean mass. */
  bodyFatLeanHeld: number;
  /** When the weight comes at the rate from here; null past ten years. */
  on: string | null;
  /** When it comes at the plan's rate as dieters reach it; null past ten years. */
  onPlanRate: string | null;
  label: string | null;
}

export interface BodyComposition {
  readingOn: string;
  readingPercent: number;
  readingWeightLb: number;
  leanLb: number;
  targetPercent: number;
  weightGoalLb: number;
  neededLb: number;
  neededLeanHeldLb: number;
  leanForGoalAtWeightGoalLb: number;
  rateLbPerWeek: number;
  planRateLbPerWeek: number;
  planLbPerWeek: number;
  rows: BodyCompositionRow[];
}

export function fetchGoals(signal?: AbortSignal): Promise<Goals> {
  return get<Goals>("/api/fitness/goals", signal);
}

/** Where the browser goes to grant OneDrive; a full navigation, not a fetch. */
export const oneDriveConnectUrl = "/api/fitness/onedrive/connect";

/** The plan a filing forecasts, as the Training tab's calendar holds it. */
export interface FilingPlanRequest {
  name: string;
  startHours: number;
  targetHours: number;
  startMiles: number;
  targetMiles: number;
  buildEndsOn: string;
  planEndsOn: string;
}

/** One goal as a filing said it. */
export interface FiledRow {
  key: string;
  tier: "primary" | "secondary" | "tertiary";
  row: number;
  label: string;
  metric: string;
  unit: string;
  lowerIsBetter: boolean;
  goal: number | null;
  dueOn: string | null;
  predicted: number | null;
  low: number | null;
  high: number | null;
  probability: number | null;
  reachOn: string | null;
  method: string;
  evidence: string;
  model: string | null;
  dataThrough: string | null;
  hoursToReach: number | null;
}

export interface FiledCheckpoint {
  on: string;
  stage: string;
  vdot: number;
  vdotLow: number;
  vdotHigh: number;
  seconds3200: number;
  fast3200: number;
  slow3200: number;
  weightLb: number | null;
}

export interface FiledPlan {
  name: string;
  startHours: number;
  targetHours: number;
  rampPerWeek: number;
  startMiles: number;
  targetMiles: number;
  weightBasis: string;
  checkpoints: FiledCheckpoint[];
}

export interface FiledPredictionDocument {
  version: number;
  filedAt: string;
  filedOn: string;
  weeklyHours: number;
  weekBasis: string;
  dueOn: string | null;
  factorsOff: string[];
  workoutsThrough: string | null;
  raceWeightNote: string | null;
  rows: FiledRow[];
  plan: FiledPlan | null;
  notFiled: string[];
  /** Every model factor and whether it was on. Filings before version 2 lack it. */
  factors?: FiledFactor[] | null;
  /** The running week assumed, and the lifting and cardio beside it. */
  week?: FiledWeek | null;
}

export interface FiledFactor {
  id: string;
  name: string;
  on: boolean;
}

export interface FiledWeek {
  runningHours: number;
  basis: string;
  loggedRunningHours: number;
  liftingHours: number;
  cardio: CardioWeek[];
}

export interface FilingResult {
  key: string;
  status: "pending" | "awaiting" | "scored" | "unscored";
  actual: number | null;
  actualOn: string | null;
  actualSource: string | null;
  error: number | null;
  inside: boolean | null;
  met: boolean | null;
}

/** A filed prediction, read only, scored by the tests since. */
export interface Filing {
  id: string;
  filedAt: string;
  filedOn: string;
  notionUrl: string | null;
  filing: FiledPredictionDocument;
  results: FilingResult[];
  score: { scored: number; total: number; held: number; brier: number | null };
}

export const fetchFilings = (signal?: AbortSignal) =>
  get<Filing[]>("/api/fitness/predictions/filings", signal);

export async function fileFilings(
  plan: FilingPlanRequest | null,
): Promise<Filing> {
  // The plan's week is the running every goal is filed at (Neb, 2026-12-23).
  const response = await send("/api/fitness/predictions/filings", "POST", {
    plan,
    weeklyHours: plan?.targetHours ?? null,
  });
  return (await response.json()) as Filing;
}

export async function linkFilingNotion(id: string, url: string): Promise<void> {
  await send(
    `/api/fitness/predictions/filings/${encodeURIComponent(id)}/notion`,
    "PUT",
    { url },
  );
}
