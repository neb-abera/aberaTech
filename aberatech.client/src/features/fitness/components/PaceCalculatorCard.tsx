import Alert from "@mui/material/Alert";
import Box from "@mui/material/Box";
import Button from "@mui/material/Button";
import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
import Chip from "@mui/material/Chip";
import CircularProgress from "@mui/material/CircularProgress";
import Link from "@mui/material/Link";
import Stack from "@mui/material/Stack";
import Table from "@mui/material/Table";
import TableBody from "@mui/material/TableBody";
import TableCell from "@mui/material/TableCell";
import TableHead from "@mui/material/TableHead";
import TableRow from "@mui/material/TableRow";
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
import MathPanel from "./MathPanel";
import { useInPart } from "./Part";
import { parseDistance } from "./ProjectionPanel";

const MILE_METERS = 1609.344;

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

/** Split distances for even pacing, shortest first. */
const SPLITS: { label: string; meters: number }[] = [
  { label: "100 m", meters: 100 },
  { label: "200 m", meters: 200 },
  { label: "400 m", meters: 400 },
  { label: "800 m", meters: 800 },
  { label: "1 km", meters: 1000 },
  { label: "1200 m", meters: 1200 },
  { label: "1 mi", meters: MILE_METERS },
  { label: "2 km", meters: 2000 },
  { label: "5 km", meters: 5000 },
  { label: "5 mi", meters: 5 * MILE_METERS },
  { label: "10 km", meters: 10000 },
];

export interface EvenSplit {
  label: string;
  meters: number;
  /** Seconds for one split at the race's average pace. */
  seconds: number;
  /** How many of this split fit in the race. */
  count: number;
}

/**
 * The time for each split when the whole race is run at one pace: race
 * time × split ÷ race distance. Only splits no longer than the race.
 */
export function evenSplits(
  raceMeters: number,
  raceSeconds: number,
): EvenSplit[] {
  return SPLITS.filter((split) => split.meters <= raceMeters + 0.5).map(
    (split) => ({
      ...split,
      seconds: (raceSeconds * split.meters) / raceMeters,
      count: raceMeters / split.meters,
    }),
  );
}

function countLabel(count: number): string {
  const rounded = Math.round(count * 100) / 100;
  return String(rounded);
}

/**
 * A split keeps tenths, as a track watch shows it: 45.0 s, 1:11.3. Ten
 * minutes and longer read m:ss.
 */
export function formatSplit(seconds: number): string {
  const tenths = Math.round(seconds * 10);
  if (tenths < 600) return `${(tenths / 10).toFixed(1)} s`;
  if (tenths >= 6000) return formatSeconds(seconds);
  const minutes = Math.floor(tenths / 600);
  const rest = (tenths % 600) / 10;
  return `${minutes}:${rest.toFixed(1).padStart(4, "0")}`;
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
  /** The race as typed, for even splits. Set before the server answers. */
  const [splitRace, setSplitRace] = React.useState<{
    label: string;
    meters: number;
    seconds: number;
  } | null>(null);
  const [equivalents, setEquivalents] = React.useState<Equivalents | null>(
    null,
  );
  const [intervals, setIntervals] = React.useState<IntervalTargets | null>(
    null,
  );
  /** Current fitness for the same reps, shown beside a what-if race. */
  const [now, setNow] = React.useState<{
    equivalents: Equivalents;
    intervals: IntervalTargets;
  } | null>(null);
  const [busy, setBusy] = React.useState(false);
  /** Whether the equivalents table is scrolled sideways. */
  const [tableScrolled, setTableScrolled] = React.useState(false);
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
      const repMeters = parseRepDistance(inputs.rep);
      const count = Number(inputs.reps);
      if (repMeters === null) {
        setError("Rep distance: a number of meters, or 0.5 mi, or 1 km.");
        return;
      }
      if (!Number.isInteger(count) || count < 1) {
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
      let race: { distanceMeters: number; seconds: number } | null = null;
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
        race = { distanceMeters, seconds };
        setSplitRace({
          label: `${inputs.distance.trim()} in ${formatSeconds(seconds)}`,
          meters: distanceMeters,
          seconds,
        });
      } else if (!hasCurrent) {
        setError("Enter a race distance and its time.");
        return;
      } else {
        setSplitRace(null);
      }

      // A tap while an earlier calculation runs starts a new one. The
      // buttons stay live, the earlier requests are cancelled, and any
      // earlier answer that still lands is dropped.
      const mine = ++latest.current;
      inFlight.current?.abort();
      const controller = new AbortController();
      inFlight.current = controller;
      const { signal } = controller;
      setBusy(true);
      setError(null);
      try {
        const compare = race !== null && hasCurrent;
        const [table, current] = await Promise.all([
          fetchEquivalents(race ?? { vdot: currentVdot }, signal),
          compare ? fetchEquivalents({ vdot: currentVdot }, signal) : null,
        ]);
        const reps = (vdot: number) =>
          fetchIntervals(
            { vdot, repMeters, reps: count, weeklyMeters },
            signal,
          );
        const [targets, currentTargets] = await Promise.all([
          reps(table.vdot),
          current ? reps(current.vdot) : null,
        ]);
        if (mine !== latest.current) return;
        setNow(
          current && currentTargets
            ? { equivalents: current, intervals: currentTargets }
            : null,
        );
        setEquivalents(table);
        setIntervals(targets);
        setBasis(
          race
            ? `${inputs.distance.trim()} in ${formatSeconds(race.seconds)}`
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

  const nowByLabel = new Map(
    (now?.equivalents.races ?? []).map((r) => [r.label, r.danielsSeconds]),
  );
  const nowByZone = new Map(
    (now?.intervals.options ?? []).map((o) => [o.zone, o]),
  );

  const hasRiegel =
    equivalents?.races.some((race) => race.riegelSeconds !== null) ?? false;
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
                helperText="meters, or 0.5 mi, 1 km"
              />
              <TextField
                size="small"
                label="Reps"
                value={reps}
                onChange={(e) => setReps(e.target.value)}
                helperText="how many"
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

        {splitRace && (
          <Box sx={{ mt: 3 }}>
            <Typography variant="subtitle1">
              Even splits for {splitRace.label}
            </Typography>
            <Typography variant="body2" sx={{ mb: 1 }}>
              <strong>
                {pacePerKm(splitRace.seconds, splitRace.meters)}/km
              </strong>{" "}
              · {pacePerMile(splitRace.seconds, splitRace.meters)}/mi. Each
              split is the race time × split ÷ race distance. No fitness model
              enters it.
            </Typography>
            <Box sx={{ overflowX: "auto" }}>
              <Table size="small" aria-label="Even splits">
                <TableHead>
                  <TableRow>
                    <TableCell>Split</TableCell>
                    <TableCell>Each in</TableCell>
                    <TableCell>In the race</TableCell>
                  </TableRow>
                </TableHead>
                <TableBody>
                  {evenSplits(splitRace.meters, splitRace.seconds).map(
                    (split) => (
                      <TableRow key={split.label}>
                        <TableCell>{split.label}</TableCell>
                        <TableCell>
                          <strong>{formatSplit(split.seconds)}</strong>
                        </TableCell>
                        <TableCell>{countLabel(split.count)}</TableCell>
                      </TableRow>
                    ),
                  )}
                </TableBody>
              </Table>
            </Box>
          </Box>
        )}

        {equivalents && basis && (
          <Box sx={{ mt: 3 }}>
            <Typography variant="subtitle1">Race equivalents</Typography>
            <Typography variant="body2" sx={{ mb: 1 }}>
              <strong>VDOT {equivalents.vdot.toFixed(1)}</strong>, from {basis}.
              Each row is a whole race at that distance, run fresh and all out
              at this fitness. Even splits above are pieces of one race.
            </Typography>
            {now && (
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
            <Box
              sx={{ overflowX: "auto" }}
              onScroll={(e) => setTableScrolled(e.currentTarget.scrollLeft > 0)}
            >
              <Table size="small" aria-label="Race equivalents">
                <TableHead>
                  <TableRow>
                    <TableCell sx={pinned(tableScrolled)}>Distance</TableCell>
                    <TableCell>{now ? "What-if" : "Daniels"}</TableCell>
                    <TableCell>Per km</TableCell>
                    <TableCell>Per mile</TableCell>
                    {now && <TableCell>You now</TableCell>}
                    {now && <TableCell>Gap</TableCell>}
                    {hasRiegel && <TableCell>Riegel</TableCell>}
                  </TableRow>
                </TableHead>
                <TableBody>
                  {equivalents.races.map((race) => (
                    <TableRow key={race.label}>
                      <TableCell sx={pinned(tableScrolled)}>
                        {race.label}
                        {race.extrapolated ? " †" : ""}
                      </TableCell>
                      <TableCell>
                        <strong>{formatSeconds(race.danielsSeconds)}</strong>
                      </TableCell>
                      <TableCell>
                        {pacePerKm(race.danielsSeconds, race.meters)}
                      </TableCell>
                      <TableCell>
                        {pacePerMile(race.danielsSeconds, race.meters)}
                      </TableCell>
                      {now && (
                        <TableCell>
                          {nowByLabel.has(race.label)
                            ? formatSeconds(
                                nowByLabel.get(race.label) as number,
                              )
                            : ""}
                        </TableCell>
                      )}
                      {now && (
                        <TableCell>
                          {nowByLabel.has(race.label)
                            ? gap(
                                race.danielsSeconds,
                                nowByLabel.get(race.label) as number,
                              )
                            : ""}
                        </TableCell>
                      )}
                      {race.riegelSeconds !== null && (
                        <TableCell>
                          {formatSeconds(race.riegelSeconds)}
                        </TableCell>
                      )}
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            </Box>
            <Typography
              variant="caption"
              component="p"
              sx={{ color: "text.secondary", mt: 1 }}
            >
              † Under 1,500 m neither model applies. Daniels&apos; tables start
              at 1,500 m, and an 800 m is 25 to 40% anaerobic (Haugen 2021).
              Sprint speed decides these rows.
              {hasRiegel
                ? ""
                : " Riegel scales an entered race, so its column shows once you enter one."}
            </Typography>
            <MathPanel
              steps={equivalents.steps}
              title="Arithmetic behind the equivalents"
            />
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

/**
 * The first column stays in view while a narrow screen scrolls the table.
 * The card behind it is translucent, so the cell turns opaque only once
 * the table is scrolled and other cells pass under it.
 */
function pinned(scrolled: boolean) {
  return {
    position: "sticky",
    left: 0,
    zIndex: 1,
    bgcolor: scrolled ? "background.default" : "transparent",
  } as const;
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

/** What-if against now: "0:42 faster (4.1%)", or "same". */
export function gap(whatIf: number, now: number): string {
  const diff = Math.round(now - whatIf);
  if (diff === 0) return "same";
  const pct = ((Math.abs(now - whatIf) / now) * 100).toFixed(1);
  return `${formatSeconds(Math.abs(diff))} ${diff > 0 ? "faster" : "slower"} (${pct}%)`;
}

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
