import Alert from "@mui/material/Alert";
import Box from "@mui/material/Box";
import Button from "@mui/material/Button";
import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
import Chip from "@mui/material/Chip";
import CircularProgress from "@mui/material/CircularProgress";
import Link from "@mui/material/Link";
import Stack from "@mui/material/Stack";
import TextField from "@mui/material/TextField";
import Typography from "@mui/material/Typography";
import * as React from "react";
import {
  type Citation,
  fetchGoals,
  type GoalRow,
  type Summary,
} from "../core/api";
import { basisOf } from "../core/basis";
import {
  type Equivalents,
  fetchEquivalents,
  fetchIntervals,
  type IntervalOption,
  type IntervalTargets,
} from "../core/calculator";
import { formatSeconds, parseClock } from "../core/format";
import { buildPaceTable, MILE_METERS, type RaceInput } from "../core/paceTable";
import MathPanel from "./MathPanel";
import PaceTable, { columnMeanings } from "./PaceTable";
import { useInPart } from "./Part";
import { parseDistance } from "./ProjectionPanel";

/** The VDOT range the server answers for. */
const MIN_VDOT = 20;
const MAX_VDOT = 90;

const RACE_PRESETS = [
  "1 mi",
  "2 mi",
  "5 km",
  "5 mi",
  "10 km",
  "10 mi",
  "21.0975 km",
  "42.195 km",
];

const PRESET_LABELS: Record<string, string> = {
  "21.0975 km": "Half marathon",
  "42.195 km": "Marathon",
};

/** A rep distance: a bare number is meters, since reps are run on a track. */
export function parseRepDistance(text: string): number | null {
  const trimmed = text.trim();
  if (/^\d*\.?\d+$/.test(trimmed)) {
    const meters = Number(trimmed);
    return meters > 0 ? meters : null;
  }
  return parseDistance(trimmed);
}

function pacePerMile(seconds: number, meters: number): string {
  return formatSeconds(seconds / (meters / MILE_METERS));
}

function pacePerKm(seconds: number, meters: number): string {
  return formatSeconds(seconds / (meters / 1000));
}

/** A running goal as a race to type: its distance and its time. */
export interface GoalRace {
  label: string;
  distance: string;
  time: string;
  lifetime: boolean;
}

/**
 * The goals that are a run at a set distance, from the goals workbook: the
 * lifetime goal first. A metric such as run-3200m or run-5mi names the
 * distance. A ruck or a pace goal is left out.
 */
export function goalRaces(rows: GoalRow[]): GoalRace[] {
  const races: GoalRace[] = [];
  for (const row of rows) {
    const match = row.metric?.match(/^run-(\d*\.?\d+)(mi|km|m)$/);
    if (!match || row.unit !== "s" || row.goal === null || row.goal <= 0) {
      continue;
    }
    const distance = `${match[1]} ${match[2]}`;
    const time = formatSeconds(row.goal);
    if (races.some((race) => race.distance === distance)) continue;
    races.push({
      label: `${distance} in ${time}`,
      distance,
      time,
      lifetime: row.lifetime === true,
    });
  }
  return races.sort((a, b) => Number(b.lifetime) - Number(a.lifetime));
}

function range(fast: number, slow: number): string {
  return `${formatSeconds(fast)} to ${formatSeconds(slow)}`;
}

function km(meters: number): string {
  return `${(meters / 1000).toFixed(2)} km`;
}

/**
 * Race equivalents from one race, and targets for a set of reps. The server
 * computes both (Domain/PaceCalculator.cs). This card collects the inputs
 * and shows every output with its arithmetic, assumptions, and sources.
 */
export default function PaceCalculatorCard({ summary }: { summary: Summary }) {
  const inPart = useInPart();
  // Current fitness: the VDOT the training paces use, from the anchor on file.
  const currentVdot = summary.anchor?.vdot ?? summary.settings.startVdot;
  const fitnessFrom = basisOf(summary.anchor);
  const hasCurrent = currentVdot >= MIN_VDOT && currentVdot <= MAX_VDOT;

  const [distance, setDistance] = React.useState("");
  const [time, setTime] = React.useState("");
  const [rep, setRep] = React.useState("400 m");
  const [reps, setReps] = React.useState("8");
  const [weekly, setWeekly] = React.useState("");

  const [basis, setBasis] = React.useState<string | null>(null);
  /**
   * The input the table shows: the race entered, or null for the VDOT on
   * file. Set on the tap, before the server answers, so the even splits
   * show at once and the server's cells read as calculating.
   */
  const [race, setRace] = React.useState<RaceInput | null>(null);
  /** Whether any calculation has started, so the table has an input. */
  const [started, setStarted] = React.useState(false);
  const [equivalents, setEquivalents] = React.useState<Equivalents | null>(
    null,
  );
  const [intervals, setIntervals] = React.useState<IntervalTargets | null>(
    null,
  );
  /** Current fitness for the same reps, shown beside a what-if race. */
  const [now, setNow] = React.useState<{
    equivalents: Equivalents;
    intervals: IntervalTargets | null;
  } | null>(null);
  const [busy, setBusy] = React.useState(false);
  const [error, setError] = React.useState<string | null>(null);
  /** His running goals from the workbook, for the goal buttons. */
  const [goals, setGoals] = React.useState<GoalRace[]>([]);
  React.useEffect(() => {
    const controller = new AbortController();
    fetchGoals(controller.signal)
      .then((read) =>
        setGoals(goalRaces(read.sections.flatMap((section) => section.rows))),
      )
      .catch(() => setGoals([]));
    return () => controller.abort();
  }, []);

  /** Each calculation's number. Only the newest one's answer is shown. */
  const latest = React.useRef(0);
  /** Cancels the requests of a calculation a newer tap replaced. */
  const inFlight = React.useRef<AbortController | null>(null);
  React.useEffect(() => () => inFlight.current?.abort(), []);
  const calculate = React.useCallback(
    async (inputs: {
      distance: string;
      time: string;
      rep: string;
      reps: string;
      weekly: string;
    }) => {
      // The reps are optional. Both empty: no interval rows. One empty:
      // the other names what is missing.
      const noRep = inputs.rep.trim() === "";
      const noCount = inputs.reps.trim() === "";
      if (noRep !== noCount) {
        setError(
          noRep
            ? "Rep distance: enter one, such as 400 m, or clear Reps too."
            : "Reps: enter how many, or clear Rep distance too.",
        );
        return;
      }
      const repMeters = noRep ? null : parseRepDistance(inputs.rep);
      const count = Number(inputs.reps);
      if (!noRep && repMeters === null) {
        setError("Rep distance: a number of meters, or 0.5 mi, or 1 km.");
        return;
      }
      if (!noCount && (!Number.isInteger(count) || count < 1)) {
        setError("Reps: a whole number, 1 or more.");
        return;
      }
      let weeklyMeters: number | null = null;
      if (inputs.weekly.trim() !== "") {
        weeklyMeters = parseDistance(inputs.weekly);
        if (weeklyMeters === null) {
          setError("Weekly distance: for example 40 mi or 65 km.");
          return;
        }
      }

      const typedRace =
        inputs.distance.trim() !== "" || inputs.time.trim() !== "";
      let entered: RaceInput | null = null;
      if (typedRace) {
        const distanceMeters = parseDistance(inputs.distance);
        const seconds = parseClock(inputs.time);
        if (distanceMeters === null) {
          setError("Race distance: for example 5 km, 2 mi, or 3000 m.");
          return;
        }
        if (seconds === null) {
          setError("Race time: for example 17:45 or 2:50:00.");
          return;
        }
        entered = {
          label: `${inputs.distance.trim()} in ${formatSeconds(seconds)}`,
          meters: distanceMeters,
          seconds,
        };
      } else if (!hasCurrent) {
        setError("Enter a race distance and its time.");
        return;
      }
      // The table takes the new input on the tap. The server's cells wait.
      setRace(entered);
      setEquivalents(null);
      setNow(null);
      setStarted(true);

      // A tap while an earlier calculation runs starts a new one. The
      // buttons stay live, the earlier requests are canceled, and any
      // earlier answer that still lands is dropped.
      const mine = ++latest.current;
      inFlight.current?.abort();
      const controller = new AbortController();
      inFlight.current = controller;
      const { signal } = controller;
      setBusy(true);
      setError(null);
      try {
        const compare = entered !== null && hasCurrent;
        const [table, current] = await Promise.all([
          fetchEquivalents(
            entered
              ? { distanceMeters: entered.meters, seconds: entered.seconds }
              : { vdot: currentVdot },
            signal,
          ),
          compare ? fetchEquivalents({ vdot: currentVdot }, signal) : null,
        ]);
        const reps = (vdot: number) =>
          repMeters === null
            ? null
            : fetchIntervals(
                { vdot, repMeters, reps: count, weeklyMeters },
                signal,
              );
        const [targets, currentTargets] = await Promise.all([
          reps(table.vdot),
          current ? reps(current.vdot) : null,
        ]);
        if (mine !== latest.current) return;
        setNow(
          current ? { equivalents: current, intervals: currentTargets } : null,
        );
        setEquivalents(table);
        setIntervals(targets);
        setBasis(
          entered
            ? entered.label
            : `your current fitness: ${fitnessFrom.words}`,
        );
      } catch (failure) {
        if (mine === latest.current) setError((failure as Error).message);
      } finally {
        if (mine === latest.current) setBusy(false);
      }
    },
    [currentVdot, hasCurrent, fitnessFrom.words],
  );

  // Opens on the athlete's own numbers: the VDOT on file and 8 × 400 m.
  const opened = React.useRef(false);
  React.useEffect(() => {
    if (opened.current || !hasCurrent) return;
    opened.current = true;
    void calculate({
      distance: "",
      time: "",
      rep: "400 m",
      reps: "8",
      weekly: "",
    });
  }, [calculate, hasCurrent]);

  const submit = (event: React.FormEvent) => {
    event.preventDefault();
    void calculate({ distance, time, rep, reps, weekly });
  };

  /** Back to the athlete's own numbers: no race, 8 × 400 m, no week. */
  const reset = () => {
    setDistance("");
    setTime("");
    setRep("400 m");
    setReps("8");
    setWeekly("");
    void calculate({
      distance: "",
      time: "",
      rep: "400 m",
      reps: "8",
      weekly: "",
    });
  };
  /** A goal as the race: equivalents and splits beside current fitness. */
  const setGoal = (goal: GoalRace) => {
    setDistance(goal.distance);
    setTime(goal.time);
    void calculate({
      distance: goal.distance,
      time: goal.time,
      rep,
      reps,
      weekly,
    });
  };
  const mainGoal = goals[0];
  const otherGoals = goals.slice(1);

  const rows = buildPaceTable({
    race,
    equivalents,
    now: now?.equivalents ?? null,
  });
  const nowByZone = new Map(
    (now?.intervals?.options ?? []).map((o) => [o.zone, o]),
  );

  const sources = uniqueSources([
    ...(equivalents?.sources ?? []),
    ...(intervals?.sources ?? []),
  ]);

  return (
    <Card
      variant="outlined"
      component="section"
      aria-label={inPart ? undefined : "Pace calculator"}
    >
      <CardContent>
        {!inPart && <Typography variant="h6">Pace calculator</Typography>}
        <Typography variant="body2" sx={{ color: "text.secondary", mb: 2 }}>
          Enter one race, run rested and all out. The calculator returns the
          equivalent time at other distances, and the target time, rest, and
          session limit for a set of reps. A goal time entered here also gives
          the split you hold for every 400 m, 800 m, km, and mile to run it at
          one even pace. Leave the race empty to use the VDOT on file
          {hasCurrent ? ` (${currentVdot.toFixed(1)})` : ""}.
        </Typography>

        <form onSubmit={submit} noValidate>
          <Stack spacing={2}>
            <TextField
              size="small"
              label="Race distance"
              value={distance}
              onChange={(e) => setDistance(e.target.value)}
              helperText="e.g. 5 km, 2 mi, 3000 m"
            />
            <Stack direction="row" sx={{ flexWrap: "wrap", gap: 0.5 }}>
              {RACE_PRESETS.map((preset) => (
                <Chip
                  key={preset}
                  size="small"
                  variant="outlined"
                  label={PRESET_LABELS[preset] ?? preset}
                  onClick={() => setDistance(preset)}
                />
              ))}
            </Stack>
            <TextField
              size="small"
              label="Race time"
              value={time}
              onChange={(e) => setTime(e.target.value)}
              helperText="h:mm:ss or mm:ss"
              slotProps={{ htmlInput: { inputMode: "text" } }}
            />
            <Stack direction={{ xs: "column", sm: "row" }} spacing={2}>
              <TextField
                size="small"
                label="Rep distance"
                value={rep}
                onChange={(e) => setRep(e.target.value)}
                helperText="optional, meters, or 0.5 mi, 1 km"
              />
              <TextField
                size="small"
                label="Reps"
                value={reps}
                onChange={(e) => setReps(e.target.value)}
                helperText="optional, how many"
                slotProps={{ htmlInput: { inputMode: "numeric" } }}
              />
              <TextField
                size="small"
                label="Weekly distance"
                value={weekly}
                onChange={(e) => setWeekly(e.target.value)}
                helperText="optional, e.g. 40 mi or 65 km"
              />
            </Stack>
            <Stack
              direction="row"
              sx={{ alignItems: "center", flexWrap: "wrap", gap: 2 }}
            >
              <Button type="submit" variant="contained">
                Calculate
              </Button>
              <Button variant="outlined" onClick={reset} disabled={!hasCurrent}>
                Reset to my fitness
              </Button>
              {mainGoal && (
                <Button variant="outlined" onClick={() => setGoal(mainGoal)}>
                  Set to my goal: {mainGoal.label}
                </Button>
              )}
              {busy && <CircularProgress size={20} aria-label="Calculating" />}
            </Stack>
            {otherGoals.length > 0 && (
              <Stack
                direction="row"
                sx={{ flexWrap: "wrap", gap: 0.5, alignItems: "center" }}
              >
                <Typography variant="body2" sx={{ color: "text.secondary" }}>
                  Other run goals:
                </Typography>
                {otherGoals.map((goal) => (
                  <Chip
                    key={goal.distance}
                    size="small"
                    variant="outlined"
                    label={goal.label}
                    onClick={() => setGoal(goal)}
                  />
                ))}
              </Stack>
            )}
          </Stack>
        </form>

        {error && (
          <Alert severity="error" sx={{ mt: 2 }} onClose={() => setError(null)}>
            {error}
          </Alert>
        )}

        {started && (
          <Box sx={{ mt: 3 }}>
            <Typography variant="subtitle1">Paces</Typography>
            <Typography variant="body2" sx={{ mb: 1 }}>
              One table answers two questions. Split in race: what each piece of{" "}
              {race ? <strong>{race.label}</strong> : "a race you enter"} takes
              at one even pace
              {race
                ? ` (${pacePerKm(race.seconds, race.meters)}/km · ${pacePerMile(race.seconds, race.meters)}/mi)`
                : ""}
              . The Race columns: what a whole race at each distance takes, run
              fresh and all out, at{" "}
              {equivalents ? (
                <strong>VDOT {equivalents.vdot.toFixed(1)}</strong>
              ) : (
                "the fitness"
              )}
              {race
                ? ", the fitness that race shows"
                : basis
                  ? `, from ${basis}`
                  : " on file"}
              . Tap ⓘ by a heading for what that column means.
            </Typography>
            {now && equivalents && (
              <Alert
                severity="info"
                sx={{ mb: 1 }}
                aria-label="What-if against now"
              >
                What-if: VDOT {equivalents.vdot.toFixed(1)}. You now: VDOT{" "}
                {now.equivalents.vdot.toFixed(1)}, from {fitnessFrom.words}. The
                what-if is{" "}
                <strong>
                  {Math.abs(equivalents.vdot - now.equivalents.vdot).toFixed(1)}{" "}
                  VDOT{" "}
                  {equivalents.vdot >= now.equivalents.vdot ? "above" : "below"}
                </strong>{" "}
                where you are.
              </Alert>
            )}
            <PaceTable
              rows={rows}
              meanings={columnMeanings({
                rows,
                race,
                vdot: equivalents?.vdot ?? null,
                nowVdot: now?.equivalents.vdot ?? null,
                basis: race ? null : basis,
              })}
            />
            <Typography
              variant="caption"
              component="p"
              sx={{ color: "text.secondary", mt: 1 }}
            >
              A gray - is no value for this input. … is calculating. † Under
              1,500 m neither model applies. Daniels&apos; tables start at 1,500
              m, and an 800 m is 25 to 40% anaerobic (Haugen 2021). Sprint speed
              decides these rows, and the formula does not reach 100 m or 200 m.
            </Typography>
            {equivalents && (
              <MathPanel
                steps={equivalents.steps}
                title="Arithmetic behind the equivalents"
              />
            )}
          </Box>
        )}

        {intervals && (
          <Box sx={{ mt: 3 }}>
            <Typography variant="subtitle1">
              Targets for {reps} × {rep}
            </Typography>
            <Stack spacing={2} sx={{ mt: 1 }}>
              {intervals.options.map((option) => (
                <IntervalBlock
                  key={option.zone}
                  option={option}
                  now={nowByZone.get(option.zone)}
                />
              ))}
            </Stack>
            <MathPanel
              steps={intervals.steps}
              title="Arithmetic behind the reps"
            />
          </Box>
        )}

        {equivalents && (
          <Box sx={{ mt: 3 }}>
            <Typography variant="subtitle1">Assumptions</Typography>
            <Box component="ul" sx={{ mt: 0.5, mb: 0, pl: 3 }}>
              {ASSUMPTIONS.map((line) => (
                <Typography key={line} component="li" variant="body2">
                  {line}
                </Typography>
              ))}
            </Box>
          </Box>
        )}

        {sources.length > 0 && (
          <Box sx={{ mt: 3 }}>
            <Typography variant="subtitle1">Sources</Typography>
            <Box component="ul" sx={{ mt: 0.5, mb: 0, pl: 3 }}>
              {sources.map((source) => (
                <Typography key={source.id} component="li" variant="body2">
                  <strong>{source.id}</strong>: {source.claim}{" "}
                  {source.url ? (
                    <Link href={source.url} target="_blank" rel="noreferrer">
                      {source.work} ({source.year})
                    </Link>
                  ) : (
                    `${source.work} (${source.year})`
                  )}
                </Typography>
              ))}
            </Box>
          </Box>
        )}
      </CardContent>
    </Card>
  );
}

const ASSUMPTIONS = [
  "The race entered was an all-out effort, run rested, on a flat course at sea level.",
  "Both models assume equal training for every distance. A marathon equivalent needs marathon mileage behind it. Riegel gave marathon times at least 10 minutes too fast for half of 2,303 recreational runners (Vickers and Vertosick 2016).",
  "Interval pace is 95 to 100% of VDOT. Repetition pace is 105 to 110%. These are the bands of the training paces card above. They land within a few seconds per 400 m of Daniels' printed tables.",
  "Rep targets are for a flat track in calm, cool weather.",
  "Set rep targets from a test you have run. Targets from a goal time are for the day you reach it.",
];

/** What each pace trains, in Daniels' words (daniels-intensities). */
const PURPOSE: Record<IntervalOption["zone"], string> = {
  I: "Trains aerobic power (VO2max). The short jog keeps breathing heavy for the whole session.",
  R: "Trains speed and running economy. Full rest keeps each rep fast and relaxed.",
};

function IntervalBlock({
  option,
  now,
}: {
  option: IntervalOption;
  now?: IntervalOption;
}) {
  const title = `${option.name} pace (${option.zone})`;
  if (!option.fits) {
    return (
      <Box>
        <Typography variant="body2">
          <strong>{title}: does not fit.</strong> {option.whyNot}
        </Typography>
        <Typography variant="body2" sx={{ color: "text.secondary" }}>
          {PURPOSE[option.zone]}
        </Typography>
      </Box>
    );
  }
  return (
    <Box aria-label={title} role="group">
      <Typography variant="body2">
        <strong>{title}:</strong> each rep in{" "}
        <strong>{range(option.fastRepSeconds, option.slowRepSeconds)}</strong>.
      </Typography>
      {now?.fits && (
        <Typography variant="body2" sx={{ color: "text.secondary" }}>
          You now: {range(now.fastRepSeconds, now.slowRepSeconds)}.
        </Typography>
      )}
      <Typography variant="body2" sx={{ color: "text.secondary" }}>
        {PURPOSE[option.zone]}
      </Typography>
      <Typography variant="body2">{option.rest}</Typography>
      <Typography variant="body2">
        Session: {km(option.sessionMeters)} of a {km(option.capMeters)} limit (
        {option.capBasis}). The limit allows {option.maxReps} reps.
      </Typography>
      {!option.withinCap && (
        <Alert severity="warning" sx={{ mt: 1 }}>
          This session is over Daniels&apos; limit for {option.name} pace. Cut
          it to {option.maxReps} reps.
        </Alert>
      )}
    </Box>
  );
}

function uniqueSources(sources: Citation[]): Citation[] {
  const seen = new Set<string>();
  return sources.filter((source) => {
    if (seen.has(source.id)) return false;
    seen.add(source.id);
    return true;
  });
}
