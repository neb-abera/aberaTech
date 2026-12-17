import WarningAmberOutlined from "@mui/icons-material/WarningAmberOutlined";
import Alert from "@mui/material/Alert";
import Box from "@mui/material/Box";
import Button from "@mui/material/Button";
import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
import Chip from "@mui/material/Chip";
import CircularProgress from "@mui/material/CircularProgress";
import Collapse from "@mui/material/Collapse";
import Link from "@mui/material/Link";
import Stack from "@mui/material/Stack";
import Table from "@mui/material/Table";
import TableBody from "@mui/material/TableBody";
import TableCell from "@mui/material/TableCell";
import TableHead from "@mui/material/TableHead";
import TableRow from "@mui/material/TableRow";
import TextField from "@mui/material/TextField";
import Tooltip from "@mui/material/Tooltip";
import Typography from "@mui/material/Typography";
import * as React from "react";
import {
  fetchGoals,
  type GoalForecast,
  type GoalRow,
  type GoalSection,
  type GoalStandard,
  type Goals,
  oneDriveConnectUrl,
  saveAvailableHours,
  saveGoalsDue,
} from "../core/api";
import { formatChance, formatSeconds } from "../core/format";
import BodyCompositionGoals, {
  BODY_GOALS_ID,
  holdsBodyGoals,
} from "./BodyCompositionGoals";
import MathPanel from "./MathPanel";
import { NumberInput } from "./NumberInput";

/** A goal's number in the unit the athlete wrote it in. */
export function formatGoalValue(unit: string, value: number): string {
  switch (unit) {
    case "s": {
      // A sprint is timed to the tenth; everything else to the second.
      if (!Number.isInteger(Math.round(value * 10) / 10) && value < 600) {
        const minutes = Math.floor(value / 60);
        const seconds = (value - minutes * 60).toFixed(1).padStart(4, "0");
        return `${minutes}:${seconds}`;
      }
      return formatSeconds(value);
    }
    case "s/mi":
      return `${formatSeconds(value)}/mi`;
    case "reps":
      return `${Math.round(value)} reps`;
    case "lb":
      return `${Number(value.toFixed(1))} lb`;
    case "%":
      return `${Number(value.toFixed(1))}%`;
    case "m":
      return `${Math.round(value)} m`;
    default:
      return String(Number(value.toFixed(2)));
  }
}

/**
 * An outside standard as a tag beside the goal: who sets it, at what level,
 * and the number when it differs from the goal ("FBI max 20"). When the goal
 * is that standard, the tag names it without repeating the number.
 */
export function standardLabel(row: GoalRow, standard: GoalStandard): string {
  const level = standard.level.replace(/\s*\(.*\)$/, "");
  if (standard.display)
    return `${standard.source} ${level} ${standard.display}`;
  const same = row.goal !== null && Math.abs(row.goal - standard.value) < 0.05;
  return same
    ? `${standard.source} ${level}`
    : `${standard.source} ${level} ${formatGoalValue(row.unit, standard.value)}`;
}

/** The tag a goal earns from the athlete's own note in column I. */
export function goalTag(row: GoalRow): string | null {
  const note = row.note ?? "";
  // A pinned goal is worked out from the 3200 m goal, so the sheet's note on
  // its old number no longer describes it. On 17 Dec 2026 the 10-mile kept
  // "inferred" from its 2 Nov note while the 5-mile and ruck showed none.
  const pinned = row.goalBasisLabel?.startsWith("pinned") ?? false;
  if (!pinned && /inferred/i.test(note)) return "inferred";
  // The note's own claim decides: "FBI PFT 10-point mark" names the FBI.
  if (/FBI PFT (maximum|10-point mark)/i.test(note)) return "FBI max";
  // Evoke is tagged from its published standards (the server's list),
  // never from a note that merely mentions it: the back squat note names
  // Evoke's 250 x5 beside a 315 goal that is not Evoke's.
  if (row.lifetime) return "lifetime";
  if (row.goalColumn === "D") return "ideal";
  return null;
}

const DAY_MS = 86_400_000;

/** The years a lifetime goal's projection, chance, and hours are read over (the server's LifetimeHorizonYears). */
export const LIFETIME_YEARS = 5;

/** Whole days from an ISO date to today, in the viewer's calendar. */
export function daysSince(on: string, today: Date = new Date()): number {
  const [y, m, d] = on.split("-").map(Number);
  const then = Date.UTC(y, m - 1, d);
  const now = Date.UTC(today.getFullYear(), today.getMonth(), today.getDate());
  return Math.max(0, Math.round((now - then) / DAY_MS));
}

/** How old a result is, short enough to sit beside it: 3d, 5wk, 7mo, 2y. */
export function ageLabel(days: number): string {
  if (days < 14) return `${days}d`;
  if (days < 70) return `${Math.round(days / 7)}wk`;
  if (days < 730) return `${Math.round(days / 30.4375)}mo`;
  return `${Math.round(days / 365.25)}y`;
}

/** An ISO date as Nov 4, 2026. */
export function formatDay(on: string): string {
  return new Date(`${on}T12:00:00`).toLocaleDateString("en-US", {
    day: "numeric",
    month: "short",
    year: "numeric",
  });
}

function agoText(days: number): string {
  return days === 0 ? "today" : days === 1 ? "1 day ago" : `${days} days ago`;
}

/** The hover text: what the number is, the date of its data, its source, and its model. */
export function latestDetail(
  current: NonNullable<GoalRow["current"]>,
  today: Date = new Date(),
): string {
  const when = current.on
    ? ` ${formatDay(current.on)} (${agoText(daysSince(current.on, today))})`
    : "";
  const lead =
    current.basis === "Modeled"
      ? `Modeled, not done as this event${when ? `, from data through${when}` : ""}`
      : current.basis === "Training"
        ? `From training${when}, a floor for the test and not a test result`
        : `Measured${when}`;
  const parts = [`${lead}: ${current.evidence}.`];
  if (current.source) parts.push(`Source: ${current.source}.`);
  if (current.model) parts.push(`Model: ${current.model}.`);
  return parts.join(" ");
}

/** The forecast's data line: the dates and sources of its data, and what it still needs. */
export function forecastDataLine(forecast: GoalForecast): string {
  const range =
    forecast.dataFrom && forecast.dataThrough
      ? forecast.dataFrom === forecast.dataThrough
        ? `Data: ${formatDay(forecast.dataThrough)}`
        : `Data: ${formatDay(forecast.dataFrom)} to ${formatDay(forecast.dataThrough)}`
      : forecast.dataThrough
        ? `Data through ${formatDay(forecast.dataThrough)}`
        : "No dated data";
  const sources = forecast.sources ? ` Sources: ${forecast.sources}.` : "";
  const line = `${range}.${sources}`;
  return forecast.needsData
    ? `${line} Needs more data: ${forecast.needsData}.`
    : line;
}

/** A date with its weekday, as the page names every day. */
export function formatDue(on: string): string {
  return new Date(`${on}T00:00:00Z`).toLocaleDateString("en-US", {
    weekday: "short",
    day: "numeric",
    month: "short",
    year: "numeric",
    timeZone: "UTC",
  });
}

/** When the central projection reaches the goal, or that the forecast cannot say. */
export function reachLine(row: GoalRow, forecast: GoalForecast): string | null {
  if (row.lifetime && row.goal !== null) {
    const goal = formatGoalValue(row.unit, row.goal);
    if (row.met) return `You hold ${goal} today.`;
    if (!forecast.reachOn) {
      return `A lifetime goal, with no due date. At this week the trajectory peaks short of ${goal}.`;
    }
    const ready =
      forecast.readyOn && forecast.readyOn !== forecast.reachOn
        ? ` An 80% chance comes on ${formatDue(forecast.readyOn)}.`
        : "";
    return `A lifetime goal, with no due date. Projected to reach ${goal} on ${formatDue(forecast.reachOn)}.${ready}`;
  }
  if (forecast.probability === null || row.goal === null) return null;
  const goal = formatGoalValue(row.unit, row.goal);
  if (row.met) return `You hold ${goal} today.`;
  if (!forecast.reachOn) {
    return forecast.method === "trajectory"
      ? null
      : `The average curve does not reach ${goal} within 10 years. It is the mean of many people, and it sets no ceiling on you. The arithmetic below shows the rate assumed.`;
  }
  const ready =
    forecast.readyOn && forecast.readyOn !== forecast.reachOn
      ? ` An 80% chance comes on ${formatDue(forecast.readyOn)}.`
      : "";
  return `Projected to reach ${goal} on ${formatDue(forecast.reachOn)}.${ready}`;
}

/** The forecast's model line, or what it does without one. */
export function forecastModelLine(forecast: GoalForecast): string {
  if (forecast.model) return `Model: ${forecast.model}.`;
  return forecast.method === "held"
    ? "No model: the goal is met today and is held, not forecast."
    : "No model: this row is not forecast.";
}

/** Inferred goals say what inferred means, beside the basis the note gives. */
export function tagDetail(tag: string, row: GoalRow): string | null {
  if (tag !== "inferred") return null;
  return `Inferred: your sheet had no usable number here, so this goal was worked out from your own records.${row.note ? ` Basis: ${row.note}` : ""}`;
}

/** What each label on this tab means. */
export const TERMS: ReadonlyArray<{ term: string; meaning: string }> = [
  {
    term: "Measured",
    meaning:
      "you did the event itself, timed or lifted, on the date shown, or a training set done to the test's standard.",
  },
  {
    term: "Modeled",
    meaning:
      "a number worked out by a named model from your other results, not done as this event. Hover over it for the model, its source data, and the date of that data.",
  },
  {
    term: "Training",
    meaning: "a training set that is a floor for the test, not a test result.",
  },
  {
    term: "Inferred",
    meaning:
      "a goal, not a result. Your sheet had no usable number, so the goal was worked out from your own records. Hover over it for the basis.",
  },
  {
    term: "Forecast",
    meaning:
      "a model's projection of the goal on the due date. Open it for the model, the dates and sources of its data, and what it still needs.",
  },
  {
    term: "Warning mark",
    meaning:
      "the forecast needs more data, such as a new time trial or more weeks of runs. Hover over it for what.",
  },
];

function Terms() {
  return (
    <Box
      component="dl"
      id="goal-terms"
      data-testid="terms"
      sx={{
        m: 0,
        display: "grid",
        gridTemplateColumns: { xs: "1fr", md: "repeat(3, 1fr)" },
        columnGap: 3,
        rowGap: 0.5,
        typography: "caption",
        color: "text.secondary",
        "& dt": { fontWeight: 600, color: "text.primary", display: "inline" },
        "& dd": { m: 0, display: "inline" },
      }}
    >
      {TERMS.map(({ term, meaning }) => (
        <div key={term}>
          <dt>{term}</dt>
          <dd>: {meaning}</dd>
        </div>
      ))}
    </Box>
  );
}

/**
 * One line a row where a column is wide enough for its chips. Narrower, the
 * cells wrap: four columns on one line ran past a 390 px phone, and on a
 * 1965 px desktop the two-column layout cut tables at their Forecast column.
 */
const WRAP_ON_PHONE = { xs: "normal", xl: "nowrap" } as const;

function Points({ value }: { value: number | null }) {
  if (value === null) return null;
  return (
    <Typography component="span" variant="body2" color="text.secondary">
      {" "}
      · {value} pts
    </Typography>
  );
}

function GoalLine({ row, test }: { row: GoalRow; test: GoalSection["test"] }) {
  const [open, setOpen] = React.useState(false);
  const tag = goalTag(row);
  const detailId = `goal-detail-${row.row}`;
  const forecast = row.forecast;

  return (
    <>
      <TableRow sx={{ "& > td": { borderBottom: open ? 0 : undefined } }}>
        <TableCell component="th" scope="row" sx={{ pl: 0 }}>
          {row.label}
        </TableCell>
        <TableCell align="right" sx={{ whiteSpace: WRAP_ON_PHONE }}>
          {row.current ? (
            <Tooltip title={latestDetail(row.current)} placement="top" arrow>
              <Box
                component="span"
                tabIndex={0}
                aria-label={`${formatGoalValue(row.unit, row.current.value)}, ${latestDetail(row.current)}`}
                sx={{ cursor: "help" }}
              >
                {formatGoalValue(row.unit, row.current.value)}
                {row.current.basis === "Modeled" ||
                row.current.basis === "Training" ? (
                  <Chip
                    size="small"
                    label={
                      row.current.basis === "Modeled" ? "modeled" : "training"
                    }
                    variant="outlined"
                    sx={{ ml: 0.5, height: 20 }}
                  />
                ) : null}
                {row.current.on ? (
                  <Typography
                    component="span"
                    variant="caption"
                    color="text.secondary"
                    data-testid="latest-age"
                  >
                    {" "}
                    {ageLabel(daysSince(row.current.on))}
                  </Typography>
                ) : null}
              </Box>
            </Tooltip>
          ) : row.metric ? (
            "untested"
          ) : (
            "not measured"
          )}
          {test ? <Points value={row.pointsNow} /> : null}
        </TableCell>
        <TableCell align="right" sx={{ whiteSpace: WRAP_ON_PHONE }}>
          {row.goal !== null
            ? formatGoalValue(row.unit, row.goal)
            : "blank in the sheet"}
          {test ? <Points value={row.pointsGoal} /> : null}
          {tag ? (
            <Tooltip title={tagDetail(tag, row) ?? ""} placement="top" arrow>
              <Chip
                size="small"
                label={tag}
                variant="outlined"
                tabIndex={0}
                sx={{ ml: 0.75, height: 20 }}
              />
            </Tooltip>
          ) : null}
          {row.goalBasis ? (
            <Tooltip title={row.goalBasis} placement="top" arrow>
              <Chip
                size="small"
                label={row.goalBasisLabel ?? "set from another goal"}
                color="primary"
                variant="outlined"
                tabIndex={0}
                sx={{ ml: 0.75, height: 20 }}
              />
            </Tooltip>
          ) : null}
          {(row.standards ?? [])
            .filter((standard) => standardLabel(row, standard) !== tag)
            .map((standard) => (
              <Tooltip
                key={standard.source}
                title={standard.note}
                placement="top"
                arrow
              >
                <Chip
                  size="small"
                  label={standardLabel(row, standard)}
                  variant="outlined"
                  tabIndex={0}
                  sx={{ ml: 0.75, height: 20 }}
                />
              </Tooltip>
            ))}
        </TableCell>
        <TableCell align="right" sx={{ pr: 0, whiteSpace: WRAP_ON_PHONE }}>
          {forecast ? (
            <Button
              size="small"
              onClick={() => setOpen((v) => !v)}
              aria-expanded={open}
              aria-controls={detailId}
              aria-label={`Forecast for ${row.label}`}
            >
              {forecast.probability !== null
                ? formatChance(forecast.probability)
                : forecast.projected !== null
                  ? formatGoalValue(row.unit, forecast.projected)
                  : "how"}
            </Button>
          ) : null}
          {forecast?.needsData ? (
            <Tooltip
              title={`Needs more data: ${forecast.needsData}.`}
              placement="top"
              arrow
            >
              <Box
                component="span"
                role="img"
                tabIndex={0}
                aria-label={`Needs more data: ${forecast.needsData}.`}
                data-testid="needs-data"
                sx={{
                  display: "inline-flex",
                  verticalAlign: "middle",
                  ml: 0.25,
                  color: "warning.main",
                  cursor: "help",
                }}
              >
                <WarningAmberOutlined sx={{ fontSize: 18 }} />
              </Box>
            </Tooltip>
          ) : null}
        </TableCell>
      </TableRow>
      {/* The drawer row exists only while open: a closed one still took the
          table's cell padding, 9 px a goal and 171 px across nineteen. */}
      {forecast && open ? (
        <TableRow>
          <TableCell colSpan={4} sx={{ py: 0, px: 0 }}>
            <Collapse in={open} appear>
              <Box id={detailId} sx={{ py: 1.5 }}>
                <Typography variant="body2">
                  {forecast.projected !== null
                    ? `${
                        row.lifetime
                          ? `In ${LIFETIME_YEARS} years${forecast.dueOn ? `, ${formatDue(forecast.dueOn)}` : ""}`
                          : `On ${forecast.dueOn ? `the due date, ${formatDue(forecast.dueOn)}` : "the due date"}`
                      }: ${formatGoalValue(row.unit, forecast.projected)}. `
                    : ""}
                  {forecast.probability !== null
                    ? `Chance of ${row.goal !== null ? formatGoalValue(row.unit, row.goal) : "the goal"} ${row.lifetime ? `within ${LIFETIME_YEARS} years` : "by then"}: ${formatChance(forecast.probability)}. `
                    : ""}
                  {forecast.hoursToReach !== null
                    ? `Running hours a week that reach it${row.lifetime ? ` within ${LIFETIME_YEARS} years` : ""}: ${forecast.hoursToReach.toFixed(1)}.`
                    : ""}
                </Typography>
                {reachLine(row, forecast) ? (
                  <Typography variant="body2" data-testid="forecast-reach">
                    {reachLine(row, forecast)}
                  </Typography>
                ) : null}
                <Typography variant="body2" color="text.secondary">
                  {forecast.evidence}
                </Typography>
                <MathPanel
                  steps={forecast.steps ?? []}
                  title="Show the arithmetic"
                />
                <Typography
                  variant="body2"
                  color="text.secondary"
                  data-testid="forecast-model"
                >
                  {forecastModelLine(forecast)}
                </Typography>
                <Typography
                  variant="body2"
                  color={forecast.needsData ? "warning.main" : "text.secondary"}
                  data-testid="forecast-data"
                >
                  {forecastDataLine(forecast)}
                </Typography>
                <Typography
                  variant="body2"
                  color="text.secondary"
                  data-testid="latest-detail"
                >
                  {row.current
                    ? `Latest: ${latestDetail(row.current)}`
                    : "Latest: nothing in the log measures this yet."}
                </Typography>
                <Typography variant="body2" color="text.secondary">
                  Sheet row {row.row}
                  {row.baseline !== null
                    ? `, baseline ${formatGoalValue(row.unit, row.baseline)}`
                    : row.baselineText
                      ? `, baseline ${row.baselineText}`
                      : ""}
                  {row.lifetime
                    ? ", goal from the Ideal column, which carries no date"
                    : row.sheetGoal != null
                      ? `, goal pinned to the lifetime 3200 m goal in place of the sheet's ${formatGoalValue(row.unit, row.sheetGoal)}`
                      : row.goalColumn === "D"
                        ? ", goal from the Ideal column because the 2027 column is blank"
                        : ""}
                  .{row.note ? ` Your note: ${row.note}` : ""}
                </Typography>
              </Box>
            </Collapse>
          </TableCell>
        </TableRow>
      ) : null}
    </>
  );
}

function SectionCard({
  section,
  goals,
  onSaved,
}: {
  section: GoalSection;
  goals: Goals;
  onSaved: () => void;
}) {
  const headingId = `goal-section-${section.name.replace(/\W+/g, "-").toLowerCase()}`;
  const bodyGoals = holdsBodyGoals(section.rows);
  // Closed at first, and opened from the heading row, so the goals still
  // fit about one desktop screen.
  const [bodyOpen, setBodyOpen] = React.useState(false);
  return (
    <Card variant="outlined" component="section" aria-labelledby={headingId}>
      <CardContent sx={{ "&:last-child": { pb: 1.5 } }}>
        <Stack
          direction="row"
          sx={{
            justifyContent: "space-between",
            alignItems: "baseline",
            mb: 1,
          }}
        >
          <Typography variant="h6" component="h2" id={headingId}>
            {section.name}
          </Typography>
          {bodyGoals ? (
            <Button
              size="small"
              onClick={() => setBodyOpen((v) => !v)}
              aria-expanded={bodyOpen}
              aria-controls={BODY_GOALS_ID}
            >
              {bodyOpen ? "Hide goals" : "Set goals"}
            </Button>
          ) : null}
          {section.test ? (
            <Typography variant="body2" color="text.secondary">
              <Typography
                component="span"
                variant="h6"
                color="text.primary"
                data-testid="points-now"
              >
                {section.pointsNow ?? "n/a"}
              </Typography>{" "}
              latest · goal {section.pointsGoal ?? "n/a"} of {section.pointsMax}{" "}
              pts
            </Typography>
          ) : null}
        </Stack>
        <Box sx={{ overflowX: "auto" }}>
          <Table
            size="small"
            aria-labelledby={headingId}
            sx={{
              "& td, & th": { py: 0.5, px: { xs: 0.5, sm: 2 } },
              "& .MuiButton-root": { minWidth: 0, px: { xs: 0.5, sm: 1 } },
              // The tags are the widest thing in a cell on a phone.
              "& .MuiChip-label": { px: { xs: 0.5, sm: 1 } },
              "& .MuiChip-root": {
                fontSize: { xs: "0.7rem", sm: "0.8125rem" },
              },
            }}
          >
            <TableHead>
              <TableRow>
                <TableCell sx={{ pl: 0 }}>Event</TableCell>
                <TableCell align="right">Latest</TableCell>
                <TableCell align="right">Goal</TableCell>
                <TableCell align="right" sx={{ pr: 0 }}>
                  Forecast
                </TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {section.rows.map((row) => (
                <GoalLine key={row.row} row={row} test={section.test} />
              ))}
            </TableBody>
          </Table>
        </Box>
        {section.scoringNote ? (
          <Typography
            variant="caption"
            color="text.secondary"
            component="p"
            sx={{ mt: 1 }}
          >
            {section.scoringNote}
          </Typography>
        ) : null}
        {bodyGoals ? (
          <BodyCompositionGoals
            goals={goals}
            rows={section.rows}
            onSaved={onSaved}
            open={bodyOpen}
          />
        ) : null}
      </CardContent>
    </Card>
  );
}

/** The sections in order, as two columns of about the same number of rows. */
export function splitByRows(sections: GoalSection[]): GoalSection[][] {
  if (sections.length < 2) return [sections];
  const sizes = sections.map((s) => s.rows.length + 1);
  const total = sizes.reduce((a, b) => a + b, 0);
  // The cut that leaves the two columns closest to equal.
  let best = 1;
  let bestGap = Number.POSITIVE_INFINITY;
  let left = 0;
  for (let cut = 1; cut < sections.length; cut++) {
    left += sizes[cut - 1];
    const gap = Math.abs(total - 2 * left);
    if (gap < bestGap) {
      bestGap = gap;
      best = cut;
    }
  }
  return [sections.slice(0, best), sections.slice(best)];
}

/**
 * The running hours a week the forecasts assume, edited where the forecasts
 * are read. Saving sends the hours alone and reads the goals again.
 */
function HoursControl({
  hours,
  onSaved,
}: {
  hours: number;
  onSaved: () => void;
}) {
  const [value, setValue] = React.useState(hours);
  const [status, setStatus] = React.useState<string | null>(null);
  const changed = Math.abs(value - hours) > 1e-9;

  return (
    <Stack direction="row" spacing={1} sx={{ alignItems: "center" }}>
      <Box sx={{ width: 150 }}>
        <NumberInput
          label="Running h/week"
          value={value}
          min={0}
          max={40}
          step={0.5}
          onCommit={setValue}
        />
      </Box>
      <Button
        size="small"
        variant="outlined"
        disabled={!changed}
        onClick={() => {
          setStatus("Saving…");
          saveAvailableHours(value)
            .then(() => {
              setStatus(null);
              onSaved();
            })
            .catch(() => setStatus("Not saved"));
        }}
      >
        Save
      </Button>
      {status ? (
        <Typography variant="caption" color="text.secondary" role="status">
          {status}
        </Typography>
      ) : null}
    </Stack>
  );
}

/** When the goals are due, and where that date comes from. */
export function dueSentence(goals: Goals): string {
  const hasLifetime = goals.sections.some((s) =>
    s.rows.some((r) => r.lifetime),
  );
  const years = goals.lifetimeHorizonYears ?? LIFETIME_YEARS;
  const lifetime = hasLifetime
    ? ` The lifetime goal has no due date and is read over ${years} years.`
    : "";
  if (!goals.dueOn) return `${lifetime.trim()} Goals are`.trim();
  const source =
    goals.dueSource === "settings"
      ? "the date set at the right"
      : "the year in your sheet's column F header";
  return `${hasLifetime ? "Every goal but the lifetime goal" : "Every goal"} is due ${formatDue(goals.dueOn)}, ${source}.${lifetime} Goals are`;
}

/**
 * The date every goal but the lifetime goal is due, edited where the
 * forecasts are read. Saving sends the date alone and reads the goals again.
 */
function DueControl({
  dueOn,
  onSaved,
}: {
  dueOn: string | null;
  onSaved: () => void;
}) {
  const [value, setValue] = React.useState(dueOn ?? "");
  const [status, setStatus] = React.useState<string | null>(null);
  const changed = value !== (dueOn ?? "") && value !== "";

  return (
    <Stack direction="row" spacing={1} sx={{ alignItems: "center" }}>
      <TextField
        label="Goals due"
        type="date"
        size="small"
        value={value}
        onChange={(event) => setValue(event.target.value)}
        slotProps={{ inputLabel: { shrink: true } }}
        sx={{ width: 170 }}
      />
      <Button
        size="small"
        variant="outlined"
        disabled={!changed}
        aria-label="Save the goals due date"
        onClick={() => {
          setStatus("Saving…");
          saveGoalsDue(value)
            .then(() => {
              setStatus(null);
              onSaved();
            })
            .catch(() => setStatus("Not saved"));
        }}
      >
        Save
      </Button>
      {status ? (
        <Typography variant="caption" color="text.secondary" role="status">
          {status}
        </Typography>
      ) : null}
    </Stack>
  );
}

function SourceLine({
  goals,
  onHoursSaved,
}: {
  goals: Goals;
  onHoursSaved: () => void;
}) {
  const { source } = goals;
  if (!source.configured) {
    return (
      <Alert severity="info">
        This deployment has no OneDrive connection set up, so the goals workbook
        cannot be read.
      </Alert>
    );
  }
  if (!source.connected) {
    return (
      <Alert
        severity="info"
        action={
          <Button color="inherit" size="small" href={oneDriveConnectUrl}>
            Connect OneDrive
          </Button>
        }
      >
        Your goals come from physical fitness goals.xlsx in OneDrive. Connect it
        once to read them.
      </Alert>
    );
  }
  const read = source.readAt ? new Date(source.readAt).toLocaleString() : null;
  return (
    <>
      {source.error ? (
        <Alert severity="warning">
          {source.error}
          {read ? ` Showing the goals as read ${read}.` : ""}
        </Alert>
      ) : null}
      <Stack
        direction={{ xs: "column", sm: "row" }}
        spacing={2}
        sx={{ alignItems: { sm: "center" }, justifyContent: "space-between" }}
      >
        <Typography variant="body2" color="text.secondary">
          {dueSentence(goals)} read from{" "}
          {source.origin === "OneDrive"
            ? "physical fitness goals.xlsx in OneDrive"
            : "the local workbook"}
          {read ? ` at ${read}` : ""}. Forecasts assume the running hours a week
          at the right.
          {goals.modeledAt ? (
            <>
              {" "}
              <span data-testid="modeled-at">
                Modeled{" "}
                {new Date(goals.modeledAt).toLocaleString("en-US", {
                  day: "numeric",
                  month: "short",
                  year: "numeric",
                  hour: "2-digit",
                  minute: "2-digit",
                })}
                {goals.workoutsThrough
                  ? ` from workouts through ${formatDay(goals.workoutsThrough)}`
                  : ""}
                .
              </span>
            </>
          ) : null}{" "}
          <Link href="#goal-terms" data-testid="terms-link">
            What measured, modeled, and inferred mean
          </Link>
          .
        </Typography>
        <Stack direction="row" spacing={2} sx={{ flexWrap: "wrap", rowGap: 1 }}>
          <DueControl
            key={goals.dueOn ?? ""}
            dueOn={goals.dueOn}
            onSaved={onHoursSaved}
          />
          <HoursControl
            key={goals.weeklyHours}
            hours={goals.weeklyHours}
            onSaved={onHoursSaved}
          />
        </Stack>
      </Stack>
    </>
  );
}

/**
 * The Goals tab: the athlete's own workbook, its groups in its order, each
 * test scored the way its graders score it, every number one click from how
 * it was made.
 */
export default function GoalsPanel({
  refresh = 0,
  onOpenFactors,
}: {
  /** Changes when a setting the forecasts read was saved elsewhere on the page. */
  refresh?: number;
  /** Opens the Forecast tab, where the model factors are set. */
  onOpenFactors?: () => void;
} = {}) {
  const [goals, setGoals] = React.useState<Goals | null>(null);
  const [error, setError] = React.useState<string | null>(null);

  const [version, setVersion] = React.useState(0);

  React.useEffect(() => {
    void version;
    void refresh;
    const controller = new AbortController();
    fetchGoals(controller.signal)
      .then(setGoals)
      .catch((e: unknown) => {
        if (controller.signal.aborted) return;
        setError(e instanceof Error ? e.message : String(e));
      });
    return () => controller.abort();
  }, [version, refresh]);

  if (error)
    return <Alert severity="error">The goals did not load: {error}</Alert>;
  if (!goals) {
    return (
      <Box sx={{ display: "flex", justifyContent: "center", py: 4 }}>
        <CircularProgress aria-label="Loading the goals" />
      </Box>
    );
  }

  return (
    <Stack spacing={2}>
      <SourceLine goals={goals} onHoursSaved={() => setVersion((v) => v + 1)} />
      <Typography variant="body2" sx={{ color: "text.secondary" }}>
        The forecasts here use the model factors set on the{" "}
        {onOpenFactors ? (
          <Link component="button" variant="body2" onClick={onOpenFactors}>
            Forecast tab
          </Link>
        ) : (
          "Forecast tab"
        )}
        .
      </Typography>
      {goals.raceWeightNote && (
        <Alert
          severity={
            goals.raceWeightNote.includes("Past the research")
              ? "warning"
              : "info"
          }
          data-testid="race-weight-note"
        >
          {goals.raceWeightNote}
        </Alert>
      )}
      {/* Two columns split by row count, in the sheet's order: the first
          sections down the left until it holds half the rows, the rest down
          the right. Every engine lays this out the same way, which CSS
          columns did not. */}
      <Box
        sx={{
          display: "grid",
          gap: 2,
          // minmax(0, …): a plain 1fr track grows to its widest table, which
          // pushed the page past a phone's edge.
          gridTemplateColumns: {
            // Two columns from lg, so the goals fit about one desktop
            // screen. Below xl the cells wrap (WRAP_ON_PHONE), so a table
            // fits its column without a sideways scroll.
            xs: "minmax(0, 1fr)",
            lg: "minmax(0, 1fr) minmax(0, 1fr)",
          },
          alignItems: "start",
        }}
      >
        {splitByRows(goals.sections).map((column) => (
          <Stack key={column[0]?.name ?? "empty"} spacing={2}>
            {column.map((section) => (
              <SectionCard
                key={section.name}
                section={section}
                goals={goals}
                onSaved={() => setVersion((v) => v + 1)}
              />
            ))}
          </Stack>
        ))}
      </Box>
      <Terms />
    </Stack>
  );
}
