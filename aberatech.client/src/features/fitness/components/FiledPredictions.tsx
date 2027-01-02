import Alert from "@mui/material/Alert";
import Box from "@mui/material/Box";
import Button from "@mui/material/Button";
import Link from "@mui/material/Link";
import Stack from "@mui/material/Stack";
import Table from "@mui/material/Table";
import TableBody from "@mui/material/TableBody";
import TableCell from "@mui/material/TableCell";
import TableHead from "@mui/material/TableHead";
import TableRow from "@mui/material/TableRow";
import TextField from "@mui/material/TextField";
import * as React from "react";
import Typography from "../../../components/Words";
import {
  type FiledRow,
  type Filing,
  type FilingPlanRequest,
  fileFilings,
  type GoalForecast,
  linkFilingNotion,
} from "../core/api";
import { longDate } from "../core/basis";
import {
  assumptionsText,
  moved,
  movedCount,
  resultFor,
  tierCounts,
} from "../core/filings";
import {
  formatChance,
  formatLbAsKg,
  formatSeconds,
  milePaceToKm,
} from "../core/format";

type Format = (unit: string, value: number) => string;

const TIME_UNITS = new Set(["s", "s/mi"]);

/** Miles to whole kilometers. Neb reads distances in SI (2026-12-21). */
function km(miles: number): number {
  return Math.round(miles * 1.609344);
}

function count(n: number, noun: string): string {
  return `${n} ${noun}${n === 1 ? "" : "s"}`;
}

/**
 * The day a filing was made, in the viewer's own zone: his iPhone's clock.
 * The server keeps the instant, in UTC, which is a day ahead in DC evenings.
 */
function filedDay(filing: Filing): string {
  return new Date(filing.filedAt).toLocaleDateString("en-US", {
    weekday: "short",
    day: "numeric",
    month: "short",
    year: "numeric",
  });
}

/** A change in words and metric units: "7 s faster", "1.4 kg higher". */
export function changeText(
  unit: string,
  change: number,
  format: Format,
): string {
  const perKm = unit === "s/mi";
  const size = perKm ? milePaceToKm(Math.abs(change)) : Math.abs(change);
  if (TIME_UNITS.has(unit)) {
    const amount = size < 60 ? `${Math.round(size)} s` : formatSeconds(size);
    return `${amount}${perKm ? " a km" : ""} ${change < 0 ? "faster" : "slower"}`;
  }
  return `${format(unit, size)} ${change < 0 ? "lower" : "higher"}`;
}

/**
 * The line above the goals: when the predictions were filed, what the
 * filing holds, how much of it is scored, and the button that files today's.
 */
export function FilingLine({
  filing,
  live,
  plan,
  onFiled,
}: {
  filing: Filing | null;
  /** Each goal's live forecast, by metric. */
  live: Map<string, GoalForecast | null | undefined>;
  /** The plan the filing forecasts; null when the log has no week yet. */
  plan: FilingPlanRequest | null;
  onFiled: (filing: Filing) => void;
}) {
  const [status, setStatus] = React.useState<string | null>(null);
  const [notion, setNotion] = React.useState("");
  const [linking, setLinking] = React.useState(false);

  const file = () => {
    setStatus("Filing");
    fileFilings(plan)
      .then((made) => {
        const at = new Date(made.filedAt).toLocaleTimeString("en-US", {
          hour: "numeric",
          minute: "2-digit",
        });
        setStatus(`Filed at ${at}`);
        onFiled(made);
      })
      .catch((e: unknown) =>
        setStatus(`Not filed: ${e instanceof Error ? e.message : String(e)}`),
      );
  };

  const button = (
    <Button
      size="small"
      variant="outlined"
      onClick={file}
      disabled={status === "Filing"}
      sx={{ whiteSpace: "nowrap", flexShrink: 0 }}
    >
      {filing ? "File again" : "File predictions"}
    </Button>
  );

  if (!filing) {
    return (
      <Alert severity="info" action={button} data-testid="filing-line">
        No prediction filed yet. Filing keeps today's forecast for every goal
        and the plan, read only. The tests you run near each date score it.
        {status ? ` ${status}.` : ""}
      </Alert>
    );
  }

  const tiers = tierCounts(filing);
  const shifted = movedCount(filing, live);
  const { scored, total } = filing.score;
  return (
    <Stack spacing={1} data-testid="filing-line">
      <Stack
        direction={{ xs: "column", sm: "row" }}
        spacing={1.5}
        sx={{ alignItems: { sm: "center" }, justifyContent: "space-between" }}
      >
        <Typography variant="body2" color="text.secondary">
          <strong>Filed predictions</strong> {filedDay(filing)}:{" "}
          {count(tiers.running, "running goal")},{" "}
          {count(tiers.tertiary, "other goal")}
          {filing.filing.plan ? ", and the plan" : ""}. {scored} of {total}{" "}
          scored.
          {shifted > 0
            ? ` The live forecast has moved on ${shifted} of them since.`
            : ""}{" "}
          {filing.notionUrl ? (
            <Link href={filing.notionUrl} target="_blank" rel="noopener">
              Notion page
            </Link>
          ) : (
            <Link
              component="button"
              variant="body2"
              onClick={() => setLinking(!linking)}
            >
              Link its Notion page
            </Link>
          )}
          {status ? ` ${status}.` : ""}
        </Typography>
        {button}
      </Stack>
      {assumptionsText(filing.filing) ? (
        <Typography
          variant="body2"
          color="text.secondary"
          data-testid="filing-assumptions"
        >
          {assumptionsText(filing.filing)}
        </Typography>
      ) : null}
      {linking && !filing.notionUrl ? (
        <Stack direction="row" spacing={1} sx={{ alignItems: "center" }}>
          <TextField
            size="small"
            label="Notion page link"
            value={notion}
            onChange={(e) => setNotion(e.target.value)}
            sx={{ flex: 1, maxWidth: 480 }}
          />
          <Button
            size="small"
            onClick={() =>
              linkFilingNotion(filing.id, notion.trim())
                .then(() => {
                  setLinking(false);
                  onFiled({ ...filing, notionUrl: notion.trim() });
                })
                .catch((e: unknown) =>
                  setStatus(e instanceof Error ? e.message : String(e)),
                )
            }
          >
            Save
          </Button>
        </Stack>
      ) : null}
    </Stack>
  );
}

/** What the filing said for one goal, under its live Forecast. */
export function FiledBlock({
  filing,
  row,
  live,
  format,
}: {
  /** Null when none is filed, undefined when the filings did not load. */
  filing: Filing | null | undefined;
  row: FiledRow | null;
  live: GoalForecast | null | undefined;
  format: Format;
}) {
  if (!filing || !row) {
    return (
      <Typography variant="body2" color="text.secondary">
        {filing
          ? "The filing of " +
            filedDay(filing) +
            " holds no forecast for this goal."
          : filing === null
            ? "Not filed yet. File predictions above the goals to keep today's forecast."
            : "The filed predictions did not load."}
      </Typography>
    );
  }

  // Tenths are for a sprint. A filed range end of a longer run is whole seconds.
  const value = (v: number | null) =>
    v === null
      ? "no value"
      : format(row.unit, row.unit === "s" && v >= 120 ? Math.round(v) : v);
  const result = resultFor(filing, row.key);
  const shift = moved(row, live);
  const due = row.dueOn ? longDate(row.dueOn) : null;

  return (
    <Stack spacing={0.75} data-testid="filed-block">
      <Typography variant="body2">
        Filed {filedDay(filing)}, read only.{" "}
        <strong>{value(row.predicted)}</strong>
        {due ? ` on ${due}` : ""}
        {row.low !== null && row.high !== null
          ? `, middle 80% ${value(row.low)} to ${value(row.high)}`
          : ""}
        .
        {row.probability !== null && row.goal !== null
          ? ` Chance of ${value(row.goal)}: ${formatChance(row.probability)}.`
          : ""}
      </Typography>
      <Typography variant="body2" color="text.secondary">
        {result?.status === "scored" && result.actual !== null
          ? `Scored by ${result.actualSource ?? "a test"} on ${longDate(result.actualOn ?? "")}: ${value(result.actual)}` +
            (result.error !== null
              ? `, ${changeText(row.unit, result.error, format)} than filed`
              : "") +
            (result.inside === null
              ? "."
              : result.inside
                ? ", inside the range."
                : ", outside the range.")
          : result?.status === "unscored"
            ? "No race or test near this date, so it was never checked."
            : ""}
        {shift !== null && live?.projected != null
          ? ` The live forecast is now ${value(live.projected)}, ${changeText(row.unit, shift, format)}.`
          : ""}
      </Typography>
      {row.tier === "primary" && filing.filing.plan ? (
        <PlanTable filing={filing} />
      ) : null}
    </Stack>
  );
}

/** Filings before 30 Dec 2026 called the rising weeks a build before the plan. */
function stageText(stage: string): string {
  return stage.replace(
    /^End of the mileage build, (\d+ km) a week$/,
    "The week reaches $1",
  );
}

/** The plan's filed checkpoints: the 3200 m and fitness at each stage. */
function PlanTable({ filing }: { filing: Filing }) {
  const plan = filing.filing.plan;
  if (!plan) return null;
  // A result column only once a race near a checkpoint has checked one.
  const checked = plan.checkpoints.some((c) => {
    const status = resultFor(filing, `plan:${c.on}`)?.status;
    return status === "scored" || status === "unscored";
  });
  return (
    <Stack spacing={0.5}>
      <Typography variant="body2" color="text.secondary">
        The plan: {plan.name}. The week rises from {km(plan.startMiles)} to{" "}
        {km(plan.targetMiles)} km, and its hours from {plan.startHours} to{" "}
        {plan.targetHours} a week, with the log's lifting and other cardio
        beside them. Weight: {plan.weightBasis}.{" "}
        {filing.filing.week
          ? `The goals above assume ${filing.filing.week.runningHours.toFixed(1)} h from today and the race weight, so each reads faster than the plan on the same date. `
          : ""}
        Under each time, its middle 80%.
      </Typography>
      {/* Its own scroller: inside the goals table's cell, a wide table
          otherwise slid the whole goal panel sideways on an iPhone. */}
      <Box sx={{ maxWidth: "100%", overflowX: "auto" }}>
        <Table
          size="small"
          aria-label="Filed plan checkpoints"
          sx={{ "& td, & th": { px: 0.75 } }}
        >
          <TableHead>
            <TableRow>
              <TableCell>When</TableCell>
              <TableCell align="right" sx={{ whiteSpace: "nowrap" }}>
                3200 m
              </TableCell>
              <TableCell align="right">VDOT</TableCell>
              {checked ? <TableCell>Result</TableCell> : null}
            </TableRow>
          </TableHead>
          <TableBody>
            {plan.checkpoints.map((c) => {
              const result = resultFor(filing, `plan:${c.on}`);
              return (
                <TableRow key={c.on}>
                  <TableCell>
                    <Box component="span" sx={{ whiteSpace: "nowrap" }}>
                      {longDate(c.on)}
                    </Box>
                    <Typography
                      variant="caption"
                      component="div"
                      color="text.secondary"
                    >
                      {stageText(c.stage)}
                      {c.weightLb ? `, at ${formatLbAsKg(c.weightLb)}` : ""}
                    </Typography>
                  </TableCell>
                  <TableCell align="right">
                    {formatSeconds(c.seconds3200)}
                    <Typography
                      variant="caption"
                      component="div"
                      color="text.secondary"
                      sx={{ whiteSpace: "nowrap" }}
                    >
                      {formatSeconds(c.fast3200)} to {formatSeconds(c.slow3200)}
                    </Typography>
                  </TableCell>
                  <TableCell align="right">{c.vdot.toFixed(1)}</TableCell>
                  {checked ? (
                    <TableCell>
                      {result?.status === "scored" && result.actual !== null
                        ? `VDOT ${result.actual.toFixed(1)}${result.inside ? ", inside" : ", outside"}`
                        : result?.status === "unscored"
                          ? "No race near the date"
                          : ""}
                    </TableCell>
                  ) : null}
                </TableRow>
              );
            })}
          </TableBody>
        </Table>
      </Box>
    </Stack>
  );
}
