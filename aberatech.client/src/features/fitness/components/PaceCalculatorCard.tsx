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
import type { Citation, Summary } from "../core/api";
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
  const currentVdot = summary.settings.startVdot;
  const hasCurrent = currentVdot >= MIN_VDOT && currentVdot <= MAX_VDOT;

  const [distance, setDistance] = React.useState("");
  const [time, setTime] = React.useState("");
  const [rep, setRep] = React.useState("400 m");
  const [reps, setReps] = React.useState("8");
  const [weekly, setWeekly] = React.useState("");

  const [basis, setBasis] = React.useState<string | null>(null);
  const [equivalents, setEquivalents] = React.useState<Equivalents | null>(
    null,
  );
  const [intervals, setIntervals] = React.useState<IntervalTargets | null>(
    null,
  );
  const [busy, setBusy] = React.useState(false);
  const [error, setError] = React.useState<string | null>(null);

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
      } else if (!hasCurrent) {
        setError("Enter a race distance and its time.");
        return;
      }

      setBusy(true);
      setError(null);
      try {
        const table = await fetchEquivalents(race ?? { vdot: currentVdot });
        const targets = await fetchIntervals({
          vdot: table.vdot,
          repMeters,
          reps: count,
          weeklyMeters,
        });
        setEquivalents(table);
        setIntervals(targets);
        setBasis(
          race
            ? `${inputs.distance.trim()} in ${formatSeconds(race.seconds)}`
            : `your current VDOT on file${
                summary.settings.vdotMeasuredOn
                  ? `, measured ${summary.settings.vdotMeasuredOn}`
                  : ""
              }`,
        );
      } catch (failure) {
        setError((failure as Error).message);
      } finally {
        setBusy(false);
      }
    },
    [currentVdot, hasCurrent, summary.settings.vdotMeasuredOn],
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
          session limit for a set of reps. Leave the race empty to use the VDOT
          on file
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
            <Stack direction="row" spacing={2} sx={{ alignItems: "center" }}>
              <Button type="submit" variant="contained" disabled={busy}>
                Calculate
              </Button>
              {busy && <CircularProgress size={20} aria-label="Calculating" />}
            </Stack>
          </Stack>
        </form>

        {error && (
          <Alert severity="error" sx={{ mt: 2 }} onClose={() => setError(null)}>
            {error}
          </Alert>
        )}

        {equivalents && basis && (
          <Box sx={{ mt: 3 }}>
            <Typography variant="subtitle1">Race equivalents</Typography>
            <Typography variant="body2" sx={{ mb: 1 }}>
              <strong>VDOT {equivalents.vdot.toFixed(1)}</strong>, from {basis}.
            </Typography>
            <Box sx={{ overflowX: "auto" }}>
              <Table size="small" aria-label="Race equivalents">
                <TableHead>
                  <TableRow>
                    <TableCell>Distance</TableCell>
                    <TableCell>Daniels</TableCell>
                    <TableCell>Per mile</TableCell>
                    {hasRiegel && <TableCell>Riegel</TableCell>}
                  </TableRow>
                </TableHead>
                <TableBody>
                  {equivalents.races.map((race) => (
                    <TableRow key={race.label}>
                      <TableCell>
                        {race.label}
                        {race.extrapolated ? " †" : ""}
                      </TableCell>
                      <TableCell>
                        <strong>{formatSeconds(race.danielsSeconds)}</strong>
                      </TableCell>
                      <TableCell>
                        {pacePerMile(race.danielsSeconds, race.meters)}
                      </TableCell>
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
                <IntervalBlock key={option.zone} option={option} />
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

function IntervalBlock({ option }: { option: IntervalOption }) {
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
