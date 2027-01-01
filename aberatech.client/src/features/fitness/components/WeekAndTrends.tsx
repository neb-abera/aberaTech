import Alert from "@mui/material/Alert";
import Button from "@mui/material/Button";
import Stack from "@mui/material/Stack";
import * as React from "react";
import Typography from "../../../components/Words";
import type { AerobicPoint, Summary } from "../core/api";
import { formatKg, formatPace } from "../core/format";
import { localToday, plannedThisWeek, type RunPlan } from "../core/runPlan";
import { AerobicTrendChart } from "./charts";
import EnduranceTrend, { enduranceTotals } from "./EnduranceTrend";
import LoadTrend, { loadVerdict } from "./LoadTrend";
import MathPanel from "./MathPanel";
import TakeawaysCard from "./TakeawaysCard";
import TrendRow from "./TrendRow";
import WeightTrajectoryChart from "./WeightTrajectoryChart";

/** Months, and easy runs in each, before the monthly trend says anything. */
export const TREND_MONTHS = 2;
export const TREND_RUNS = 4;

/** What to do first, then the numbers behind it, one closed row each. */
export default function WeekAndTrends({
  summary,
  plan,
}: {
  summary: Summary;
  /** The running plan, for this week's planned minutes. */
  plan: RunPlan;
}) {
  if (summary.activityCount === 0) {
    return (
      <Alert severity="info">
        No activities yet. Upload a Garmin or Hevy export on the Data tab to
        fill in the training charts.
      </Alert>
    );
  }

  const volume = enduranceTotals(summary.dailyVolume);
  const month = summary.aerobicTrend[summary.aerobicTrend.length - 1];
  const lifts = latestPerExercise(summary);
  const planned = plannedThisWeek(plan, localToday());

  return (
    <Stack spacing={2}>
      <TakeawaysCard summary={summary} />

      <div>
        {summary.weight && (
          <TrendRow title="Weight" reading={summary.weight.reading}>
            <WeightTrajectoryChart weight={summary.weight} />
            <Notes notes={summary.weight.notes} />
            <MathPanel steps={summary.weight.steps} />
          </TrendRow>
        )}
        {summary.calories && (
          <TrendRow title="Calories" reading={summary.calories.reading}>
            <Notes notes={summary.calories.notes} />
            <MathPanel steps={summary.calories.steps} />
          </TrendRow>
        )}
        <TrendRow
          title="Endurance"
          reading={`${Math.round(volume.last7)} min in the last 7 days, ${Math.round(volume.perWeek28)} a week over 28${planned === null ? "" : `, ${Math.round(planned)} planned this week, Sunday to Saturday`}`}
        >
          <EnduranceTrend
            days={summary.dailyVolume}
            weeks={summary.weeklyVolume}
          />
        </TrendRow>
        {month && (
          <TrendRow
            title={`Easy pace at ${summary.settings.referenceHr} bpm`}
            reading={`${formatPace(month.medianSecPerKm)} in ${monthName(month.month)}, ${count(month.runs, "run")}`}
          >
            <EasyPaceTrend summary={summary} month={month} />
          </TrendRow>
        )}
        <TrendRow title="Training load" reading={loadReading(summary)}>
          <LoadTrend durability={summary.durability} />
        </TrendRow>
        {lifts.length > 0 && (
          <TrendRow
            title="Strength"
            reading={`${lifts[0].exercise} ${formatKg(lifts[0].e1RmKg)} on ${lifts[0].date}`}
          >
            <Typography variant="body2" sx={{ color: "text.secondary", mb: 1 }}>
              Estimated one-rep max: the weight you could lift once, from the
              latest sets by the Epley formula.
            </Typography>
            {lifts.map((point) => (
              <Typography key={point.exercise} variant="body2">
                {point.exercise}: <strong>{formatKg(point.e1RmKg)}</strong> on{" "}
                {point.date}
              </Typography>
            ))}
          </TrendRow>
        )}
      </div>
    </Stack>
  );
}

function Notes({ notes }: { notes: string[] }) {
  return notes.map((note) => (
    <Typography key={note} variant="body2" sx={{ mb: 1 }}>
      {note}
    </Typography>
  ));
}

function EasyPaceTrend({
  summary,
  month,
}: {
  summary: Summary;
  month: AerobicPoint;
}) {
  const spread = summary.deficiencySpread;
  const graded = month.gradedRuns ?? 0;
  const surfaces = [
    month.indoorRuns > 0 ? `${month.indoorRuns} on a treadmill` : null,
    graded > 0
      ? `${graded} on an incline, read at their flat-equivalent pace`
      : null,
  ].filter((part) => part !== null);
  return (
    <>
      <Typography variant="body2" sx={{ color: "text.secondary", mb: 1 }}>
        The median pace of each month&apos;s steady easy runs, scaled to your
        aerobic threshold heart rate, {summary.settings.referenceHr} bpm. A
        faster pace at the same heart rate is a bigger aerobic base. It is an
        estimate from training runs and sets no threshold.
      </Typography>
      {surfaces.length > 0 && (
        <Typography variant="body2" sx={{ mb: 1 }}>
          {monthName(month.month)}: {count(month.runs, "run")},{" "}
          {surfaces.join(", ")}.
        </Typography>
      )}
      {spread !== null && (
        <Typography variant="body2" sx={{ mb: 1 }}>
          Lactate threshold pace is{" "}
          <strong>{(spread * 100).toFixed(0)}%</strong> faster than aerobic
          threshold pace,{" "}
          {spread > 0.1
            ? "over the 10% deficiency line. More easy volume narrows it."
            : "inside the 10% line."}
        </Typography>
      )}
      <GatedTrend points={summary.aerobicTrend} />
    </>
  );
}

/**
 * The monthly trend, kept closed until two months hold four easy runs each:
 * a median of one or two runs is noise. It says what it is waiting for, and
 * can still be opened.
 */
function GatedTrend({ points }: { points: Summary["aerobicTrend"] }) {
  const [shown, setShown] = React.useState(false);
  const enough = points.filter((p) => p.runs >= TREND_RUNS).length;
  if (enough >= TREND_MONTHS || shown) {
    return <AerobicTrendChart points={points} />;
  }
  return (
    <Alert
      severity="info"
      action={
        <Button color="inherit" size="small" onClick={() => setShown(true)}>
          Show anyway
        </Button>
      }
    >
      Needs more data: {TREND_MONTHS} months with {TREND_RUNS} or more easy runs
      each. {enough} so far.
    </Alert>
  );
}

function loadReading({ durability }: Summary): string {
  const { label } = loadVerdict(durability.acwr);
  return durability.acwr === null
    ? label
    : `${durability.acwr.toFixed(2)}× the 4-week average, ${label}`;
}

const count = (n: number, noun: string) => `${n} ${noun}${n === 1 ? "" : "s"}`;

/** "2026-12" as "December". */
function monthName(month: string): string {
  return new Date(`${month}-01T00:00:00Z`).toLocaleDateString("en-US", {
    month: "long",
    timeZone: "UTC",
  });
}

/** Each lift's newest estimate, the most recent lift first. */
function latestPerExercise(summary: Summary) {
  const byExercise = new Map<string, Summary["strengthTrend"][number]>();
  for (const point of summary.strengthTrend) {
    const existing = byExercise.get(point.exercise);
    if (!existing || existing.date < point.date) {
      byExercise.set(point.exercise, point);
    }
  }
  return [...byExercise.values()].sort(
    (a, b) => b.date.localeCompare(a.date) || b.e1RmKg - a.e1RmKg,
  );
}
