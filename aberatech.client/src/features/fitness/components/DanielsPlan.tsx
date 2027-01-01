import ChevronLeftIcon from "@mui/icons-material/ChevronLeftRounded";
import ChevronRightIcon from "@mui/icons-material/ChevronRightRounded";
import ExpandMoreIcon from "@mui/icons-material/ExpandMoreRounded";
import Accordion from "@mui/material/Accordion";
import AccordionDetails from "@mui/material/AccordionDetails";
import AccordionSummary from "@mui/material/AccordionSummary";
import Alert from "@mui/material/Alert";
import Box from "@mui/material/Box";
import Button from "@mui/material/Button";
import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
import IconButton from "@mui/material/IconButton";
import Link from "@mui/material/Link";
import Stack from "@mui/material/Stack";
import Table from "@mui/material/Table";
import TableBody from "@mui/material/TableBody";
import TableCell from "@mui/material/TableCell";
import TableHead from "@mui/material/TableHead";
import TableRow from "@mui/material/TableRow";
import Typography from "@mui/material/Typography";
import * as React from "react";
import type { RepeatTime, Summary } from "../core/api";
import { basisOf } from "../core/basis";
import {
  bandRow,
  lactateRow,
  paceRows,
  paceText,
  speedText,
} from "../core/paceRows";
import {
  addDays,
  type CalendarLag,
  dayName,
  duration,
  hasSteps,
  localToday,
  type PlannedRun,
  type PlannedSet,
  type PlannedStep,
  type PlanWeek,
  paceLabel,
  planIncline,
  planLevels,
  planPaces,
  planWeeks,
  qualityOf,
  type RunPlan,
  runsFrom,
  shortDay,
  speedLabel,
  speedName,
  stepIncline,
  stepLabel,
  stepText,
  treadmillSpeeds,
  weekFor,
} from "../core/runPlan";
import { useInPart } from "./Part";
import {
  beltKmh,
  COST_RATIO,
  DEFAULT_GRADE_PERCENT,
} from "./TreadmillGradeCard";

const NOTION_PLAN = "https://app.notion.com/p/4453731a4cfa81cbb792e4d4b2249f8c";

const SOURCES = [
  {
    label: "Daniels' Running Formula, 4th ed. (2021), ch. 12, preview",
    url: "https://books.google.com/books?id=lSwOEAAAQBAJ",
  },
  {
    label: "Daniels' Running Formula, 3rd ed. (2014), ch. 10, preview",
    url: "https://books.google.com/books?id=ovN6DwAAQBAJ",
  },
  {
    label: "Jack Daniels, Increasing weekly mileage (V.O2, 17 Jul 2015)",
    url: "https://www.youtube.com/watch?v=wnEI8MPVOas",
  },
];

/** Today, kept right on a page left open past midnight. */
function useToday(): string {
  const [today, setToday] = React.useState(() => localToday());
  React.useEffect(() => {
    const check = () => setToday(localToday());
    document.addEventListener("visibilitychange", check);
    const timer = window.setInterval(check, 60_000);
    return () => {
      document.removeEventListener("visibilitychange", check);
      window.clearInterval(timer);
    };
  }, []);
  return today;
}

/**
 * The Daniels plan: what to run today, then the week, with no taps. It is
 * read live from the intervals.icu calendar, which also feeds the watch.
 * Time leads, the treadmill speed follows, and distance is an estimate.
 * Neb, 2026-12-29. On the Training tab it sits in the section box every
 * other section has, which carries its title (Neb, 2026-12-30).
 *
 * Every treadmill speed is at his incline, 1%, and says so. The pace beside
 * it is the road and track pace, unchanged. A quality session carries
 * Daniels' Q1 to Q3 label, and a day with no run gives his E day rule in
 * place of "rest" (Neb, 2026-12-30).
 *
 * A run dated today or later arrives with the speed, pace, and repetition
 * time of his VDOT today, from the server function the pace table's rows come
 * from. A run before today arrives as the calendar has it. This file converts
 * no band pace to a speed.
 */
export default function DanielsPlan({
  plan,
  summary,
  onRetry,
}: {
  plan: RunPlan;
  summary: Summary;
  onRetry: () => void;
}) {
  const today = useToday();
  const heading = React.useId();
  const inPart = useInPart();

  return (
    <Box
      component={inPart ? "div" : "section"}
      aria-labelledby={inPart ? undefined : heading}
    >
      {!inPart && (
        <Typography id={heading} variant="h6" component="h2" sx={{ mb: 1 }}>
          Daniels plan
        </Typography>
      )}
      {plan.status === "loading" && (
        <Typography
          role="status"
          sx={{ color: "text.secondary", minHeight: 320 }}
        >
          Reading the plan from intervals.icu
        </Typography>
      )}
      {plan.status === "failed" && (
        <Alert
          severity="warning"
          action={
            <Button color="inherit" size="small" onClick={onRetry}>
              Try again
            </Button>
          }
        >
          intervals.icu did not send the plan.
        </Alert>
      )}
      {plan.status === "unconfigured" && (
        <Alert severity="info">
          The plan needs an intervals.icu key. This copy of the site has none.
        </Alert>
      )}
      {plan.status === "ready" && plan.runs.length === 0 && (
        <Alert severity="info">
          No planned runs are on the intervals.icu calendar.
        </Alert>
      )}
      {plan.status === "ready" && plan.runs.length > 0 && (
        <Plan
          runs={plan.runs}
          behind={plan.behind ?? null}
          write={plan.writes ? { failed: plan.writeFailed ?? null } : null}
          summary={summary}
          today={today}
        />
      )}
    </Box>
  );
}

/** The site's write to the calendar, on a copy that makes one. */
interface CalendarWrite {
  /** The words of the last pass, when it failed. */
  failed: string | null;
}

function Plan({
  runs,
  behind,
  write,
  summary,
  today,
}: {
  runs: PlannedRun[];
  behind: CalendarLag | null;
  write: CalendarWrite | null;
  summary: Summary;
  today: string;
}) {
  const weeks = React.useMemo(() => planWeeks(runs), [runs]);
  const [picked, setPicked] = React.useState<string | null>(null);
  const current = weekFor(weeks, today);
  const shown = weeks.find((w) => w.start === picked) ?? current;
  if (!shown || !current) return null;
  const paces = paceRows(summary).length > 0;
  // The E pace an E day is run at, at his VDOT today.
  const easy = behind?.now ?? planPaces(runs)[0]?.step ?? null;
  const incline = planIncline(runs);

  // A wide screen puts his paces under today's run, beside the week. A phone
  // stacks today's run, the week, then the paces.
  return (
    <>
      <Box
        sx={{
          display: "grid",
          gap: 2,
          gridTemplateColumns: { xs: "minmax(0, 1fr)", md: "5fr 7fr" },
          gridTemplateRows: { md: "auto 1fr" },
          gridTemplateAreas: {
            xs: paces ? '"today" "week" "paces"' : '"today" "week"',
            md: paces ? '"today week" "paces week"' : '"today week"',
          },
          alignItems: "start",
          mb: 1,
        }}
      >
        <Box sx={{ gridArea: "today", minWidth: 0 }}>
          <Today runs={runs} today={today} easy={easy} />
        </Box>
        <Box sx={{ gridArea: "week", minWidth: 0 }}>
          <Week
            week={shown}
            total={weeks.length}
            today={today}
            current={current}
            easy={easy}
            incline={incline}
            onMove={(by) =>
              setPicked(weeks[shown.number - 1 + by]?.start ?? shown.start)
            }
            onCurrent={() => setPicked(null)}
          />
        </Box>
        <Paces summary={summary} />
      </Box>
      <Details
        weeks={weeks}
        runs={runs}
        behind={behind}
        write={write}
        summary={summary}
        today={today}
        incline={incline}
      />
    </>
  );
}

/** "5:40" for 340 seconds per km, and "1:46" for a 106 second repeat. */
function minutes(seconds: number): string {
  const whole = Math.round(seconds);
  return `${Math.floor(whole / 60)}:${String(whole % 60).padStart(2, "0")}`;
}

/** "Treadmill at 1% incline, km/h", the head of a speed column. */
const beltHead = (incline: number | null) =>
  incline === null
    ? "Treadmill, km/h"
    : `Treadmill at ${incline}% incline, km/h`;

/** Daniels' rule for a day with no run, at the calendar's E speed and pace. */
function easyDayRule(easy: PlannedStep | null): string {
  const speed = easy && speedLabel(easy);
  const pace = easy && paceLabel(easy);
  if (!easy || !speed) return "an E run of 30 minutes or more";
  const incline = stepIncline(easy);
  const belt =
    incline === null
      ? `${speed} on the treadmill`
      : `${speed} on ${incline}% incline`;
  return `an E run of 30 minutes or more at ${belt}${pace ? `, or ${pace} on the road` : ""}`;
}

/** A repeat's time at the Repetition pace: "200 m in 53 to 55 s". */
function repeat({ meters, fastSeconds, slowSeconds }: RepeatTime): string {
  return slowSeconds < 100
    ? `${meters} m in ${fastSeconds} to ${slowSeconds} s`
    : `${meters} m in ${minutes(fastSeconds)} to ${minutes(slowSeconds)}`;
}

/**
 * His Daniels paces, in sight with no taps: Easy, Moderate, Marathon,
 * Threshold, Interval, and Repetition. Min per km is the road and track pace.
 * The treadmill speed is at his saved incline, 1% when none is saved. Each
 * band's speed is the server's, the number a planned step of that pace
 * carries in the week beside this table. Neb, 2026-12-30.
 *
 * His lactate threshold pace sits under T when he has logged one. It is the
 * one row that comes from a test of his own and no formula. Neb, 2026-12-31.
 *
 * The rows and their order come from paceRows, the same as on the Calculators
 * tab. Each band reads faster end first in both columns, from paceText.
 */
const NAME_WRAPS = { "&&": { whiteSpace: "normal" } };

function Paces({ summary }: { summary: Summary }) {
  const rows = paceRows(summary);
  if (rows.length === 0) return null;
  const repetition = bandRow(rows, "R");
  const moderate = bandRow(rows, "Mod") !== undefined;
  const lactate = lactateRow(rows);
  const grade = summary.settings.treadmillGradePercent ?? DEFAULT_GRADE_PERCENT;
  const vdot = summary.anchor?.vdot?.toFixed(1) ?? summary.settings.startVdot;
  return (
    <Card
      variant="outlined"
      component="section"
      aria-label="Your training paces"
      sx={{ gridArea: "paces", minWidth: 0 }}
    >
      <CardContent>
        <Typography component="h3" sx={{ fontWeight: 600 }}>
          Your training paces
        </Typography>
        <Table
          size="small"
          aria-label="Your training paces"
          sx={{
            ...TABLE_FIT,
            // A pace's name stays on one line.
            "& tbody th": { whiteSpace: "nowrap" },
            // Under 375 px, the narrowest phone the site is laid out for,
            // the three columns can be wider than the card. There a name
            // wraps between its words and the text is caption size.
            "@media (max-width: 374.98px)": {
              "& th, & td": { fontSize: "0.75rem" },
              "& tbody th": { whiteSpace: "normal" },
            },
          }}
        >
          <TableHead>
            <TableRow>
              <TableCell>Pace</TableCell>
              <TableCell>Min per km</TableCell>
              <TableCell>{beltHead(grade)}</TableCell>
            </TableRow>
          </TableHead>
          <TableBody>
            {rows.map((row) => (
              <TableRow key={row.zone}>
                {/* The longest name wraps on a phone. The others set the
                    column's width. */}
                <TableCell
                  component="th"
                  scope="row"
                  sx={row.kind === "lactate" ? NAME_WRAPS : undefined}
                >
                  <strong>{row.zone}</strong> {row.name}
                </TableCell>
                <TableCell>{paceText(row, minutes)}</TableCell>
                <TableCell>
                  {speedText(row, (end) => beltKmh(end, grade))}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
        <Typography variant="body2" sx={{ mt: 1 }}>
          From your VDOT today, {vdot}, by the Daniels and Gilbert formula.
          {repetition?.repeats?.length
            ? ` Repetition: ${repetition.repeats.map(repeat).join(", ")}.`
            : ""}
        </Typography>
        {moderate && (
          <Typography variant="body2">
            Mod is 12 to 19 s per km (20 to 30 s per mile) faster than the
            middle of your E band.
          </Typography>
        )}
        {lactate && (
          <Typography variant="body2">
            LT is the lactate threshold pace you logged from your test, on the
            Data tab.
            {lactate.againstThreshold && ` It is ${lactate.againstThreshold}.`}
          </Typography>
        )}
        <Typography variant="body2" sx={{ color: "text.secondary" }}>
          Min per km is the pace on road or track. The treadmill speed is the
          one at {grade}% incline that costs the same
          {grade > 0 &&
            `, ${(COST_RATIO * grade).toFixed(1)}% under the road speed`}
          . Change the incline on the Data tab.
        </Typography>
      </CardContent>
    </Card>
  );
}

/** "Today, Tuesday 5 January", "Tomorrow, …", or the day alone. */
function relativeDay(date: string, today: string): string {
  if (date === today) return `Today, ${dayName(date)}`;
  if (date === addDays(today, 1)) return `Tomorrow, ${dayName(date)}`;
  return dayName(date);
}

function Today({
  runs,
  today,
  easy,
}: {
  runs: PlannedRun[];
  today: string;
  easy: PlannedStep | null;
}) {
  const next = runs.find((r) => r.date >= today);
  const day = next ? runs.filter((r) => r.date === next.date) : [];
  const started = runs[0].date <= today;

  return (
    <Card variant="outlined" component="section" aria-label="Today's run">
      <CardContent>
        {!next && (
          <Typography>
            The plan ended on {dayName(runs[runs.length - 1].date)}.
          </Typography>
        )}
        {next && next.date !== today && (
          <Typography sx={{ mb: 1 }}>
            {started
              ? `E day, ${dayName(today)}. No run is needed: the week reaches its time on the other days. To run anyway, take ${easyDayRule(easy)}. Next:`
              : `The plan starts ${dayName(next.date)}.`}
          </Typography>
        )}
        {next && (
          <Typography variant="body2" sx={{ color: "text.secondary" }}>
            {relativeDay(next.date, today)}
          </Typography>
        )}
        <Stack spacing={3}>
          {day.map((run, i) => (
            // biome-ignore lint/suspicious/noArrayIndexKey: a day's runs never reorder
            <RunInFull key={i} run={run} />
          ))}
        </Stack>
      </CardContent>
    </Card>
  );
}

/** A run's name, with Daniels' Q1 to Q3 label set apart on a quality day. */
function RunName({ run }: { run: PlannedRun }) {
  const { label, name } = qualityOf(run);
  return (
    <>
      {label && (
        <>
          <Box
            component="span"
            sx={{
              px: 0.75,
              borderRadius: 1,
              // On primary.main the label measured 3.65 to 1. On primary.dark
              // it is 6.0 to 1 in both schemes.
              bgcolor: "primary.dark",
              color: "primary.contrastText",
              fontWeight: 700,
            }}
          >
            {label}
          </Box>{" "}
        </>
      )}
      {name}
    </>
  );
}

function RunInFull({ run }: { run: PlannedRun }) {
  const speeds = treadmillSpeeds(run);
  return (
    <div>
      <Typography variant="h6" component="h3">
        <RunName run={run} />
      </Typography>
      {run.minutes !== null && (
        <Typography
          sx={{ fontSize: "2.5rem", fontWeight: 700, lineHeight: 1.2 }}
        >
          {run.minutes} min
        </Typography>
      )}
      {speeds.map((step) => (
        <Box key={speedLabel(step)} sx={{ mt: 1 }}>
          <Typography sx={{ fontSize: "1.375rem", fontWeight: 600 }}>
            {speedLabel(step)}
          </Typography>
          <Typography variant="body2" sx={{ color: "text.secondary" }}>
            {speedName(step)}
            {stepIncline(step) !== null &&
              `, treadmill at ${stepIncline(step)}% incline`}
          </Typography>
          {paceLabel(step) && (
            <Typography variant="body2" sx={{ color: "text.secondary" }}>
              {paceLabel(step)} on road or track
            </Typography>
          )}
        </Box>
      ))}
      {run.kilometers !== null && (
        <Typography sx={{ mt: 1 }}>About {run.kilometers} km</Typography>
      )}
      {hasSteps(run) && <Steps sets={run.sets} />}
    </div>
  );
}

/** Every step, in order: how long, what, and the treadmill speed. */
function Steps({ sets }: { sets: PlannedSet[] }) {
  if (sets.length === 0) return null;
  return (
    <Stack
      component="ol"
      aria-label="Steps"
      spacing={1}
      sx={{ listStyle: "none", p: 0, m: 0, mt: 2 }}
    >
      {sets.map((set, i) => (
        <Box
          component="li"
          // biome-ignore lint/suspicious/noArrayIndexKey: a run's steps never reorder
          key={i}
          sx={
            set.times > 1
              ? { borderLeft: 3, borderColor: "primary.main", pl: 1.5 }
              : undefined
          }
        >
          {set.times > 1 && (
            <Typography variant="body2" sx={{ fontWeight: 600 }}>
              {set.times} times
            </Typography>
          )}
          {set.steps.map((step, j) => {
            const { amount, name } = stepLabel(step);
            return (
              <Typography
                // biome-ignore lint/suspicious/noArrayIndexKey: a set's steps never reorder
                key={j}
                variant="body2"
              >
                <strong>{amount}</strong> {name}
                {speedLabel(step) && (
                  <>
                    , <strong>{speedLabel(step)}</strong>
                  </>
                )}
                {paceLabel(step) && ` (${paceLabel(step)})`}
                {step.unknown && (
                  <Box component="span" sx={{ color: "text.secondary" }}>
                    {" "}
                    Not a step this page knows. These are the calendar's
                    numbers.
                  </Box>
                )}
              </Typography>
            );
          })}
        </Box>
      ))}
    </Stack>
  );
}

function Week({
  week,
  total,
  today,
  current,
  easy,
  incline,
  onMove,
  onCurrent,
}: {
  week: PlanWeek;
  total: number;
  today: string;
  current: PlanWeek;
  /** The calendar's E step, for a day with no run. */
  easy: PlannedStep | null;
  /** The incline the calendar's treadmill speeds are for. */
  incline: number | null;
  onMove: (by: number) => void;
  onCurrent: () => void;
}) {
  const days = Array.from({ length: 7 }, (_, i) => addDays(week.start, i));
  const quality = week.runs
    .map((run) => ({ label: qualityOf(run).label, date: run.date }))
    .filter((q) => q.label !== null)
    .map((q) => `${q.label} ${dayName(q.date).slice(0, 3)}`);
  const easySpeed = easy && speedLabel(easy);
  return (
    <Card variant="outlined" component="section" aria-label="The week">
      <CardContent>
        <Stack
          direction="row"
          sx={{ alignItems: "center", justifyContent: "space-between" }}
        >
          <IconButton
            aria-label="Week before"
            disabled={week.number === 1}
            onClick={() => onMove(-1)}
          >
            <ChevronLeftIcon />
          </IconButton>
          <Box aria-live="polite" sx={{ textAlign: "center" }}>
            <Typography variant="h6" component="h3">
              {shortDay(week.start)} to {shortDay(week.end)}
            </Typography>
            <Typography variant="body2" sx={{ color: "text.secondary" }}>
              Week {week.number} of {total}
            </Typography>
            <Typography>
              <strong>{duration(week.minutes)}</strong> on {week.runs.length}{" "}
              {week.runs.length === 1 ? "run" : "runs"},{" "}
              <Box component="span" sx={{ whiteSpace: "nowrap" }}>
                about {Math.round(week.kilometers)} km
              </Box>
            </Typography>
            {quality.length > 0 && (
              <Typography variant="body2">
                Quality days:{" "}
                {quality.map((day, i) => (
                  <React.Fragment key={day}>
                    {i > 0 && ", "}
                    {/* A label and its day stay on one line. */}
                    <Box component="span" sx={{ whiteSpace: "nowrap" }}>
                      {day}
                    </Box>
                  </React.Fragment>
                ))}
                .
              </Typography>
            )}
          </Box>
          <IconButton
            aria-label="Week after"
            disabled={week.number === total}
            onClick={() => onMove(1)}
          >
            <ChevronRightIcon />
          </IconButton>
        </Stack>
        {week.start !== current.start && (
          <Box sx={{ textAlign: "center" }}>
            <Button size="small" onClick={onCurrent}>
              Back to {shortDay(current.start)} to {shortDay(current.end)}
            </Button>
          </Box>
        )}
        {incline !== null && (
          <Typography
            variant="body2"
            sx={{ mt: 1, color: "text.secondary", textAlign: "center" }}
          >
            Treadmill km/h is at {incline}% incline. Min per km is for road or
            track.
          </Typography>
        )}
        {/* Keyed by week, so a day opened in one week is closed in the next. */}
        <Box key={week.start} sx={{ mt: 1 }}>
          {days.map((date) => {
            const runs = week.runs.filter((r) => r.date === date);
            return runs.length === 0 ? (
              <DayLine key={date} date={date} today={today}>
                <Box component="span" sx={{ minWidth: 0 }}>
                  <Typography component="span" sx={{ display: "block" }}>
                    E day
                  </Typography>
                  <Typography
                    component="span"
                    variant="body2"
                    sx={{ display: "block", color: "text.secondary" }}
                  >
                    No run needed, or 30 min or more
                    {easySpeed && ` at ${easySpeed}`}
                  </Typography>
                </Box>
              </DayLine>
            ) : (
              runs.map((run, i) => (
                <RunLine
                  // biome-ignore lint/suspicious/noArrayIndexKey: a day's runs never reorder
                  key={`${date}-${i}`}
                  run={run}
                  today={today}
                />
              ))
            );
          })}
        </Box>
      </CardContent>
    </Card>
  );
}

function DayLabel({ date, today }: { date: string; today: string }) {
  return (
    <Typography
      component="span"
      variant="body2"
      sx={{ width: "5.5rem", flexShrink: 0, fontWeight: 600 }}
    >
      {dayName(date).slice(0, 3)} {shortDay(date)}
      {date === today && (
        <Box
          component="span"
          sx={{ display: "block", color: "accentText.primary" }}
        >
          Today
        </Box>
      )}
      {date === addDays(today, 1) && (
        <Box component="span" sx={{ display: "block", fontWeight: 400 }}>
          Tomorrow
        </Box>
      )}
    </Typography>
  );
}

function DayLine({
  date,
  today,
  children,
}: {
  date: string;
  today: string;
  children: React.ReactNode;
}) {
  return (
    <Stack
      direction="row"
      aria-current={date === today ? "date" : undefined}
      sx={{
        px: 1,
        py: 1,
        borderTop: 1,
        borderColor: "divider",
        bgcolor: date === today ? "action.selected" : "transparent",
      }}
    >
      <DayLabel date={date} today={today} />
      {children}
    </Stack>
  );
}

/** A run as the week lists it: time, treadmill speed and pace, distance. */
function RunWords({ run }: { run: PlannedRun }) {
  return (
    <Box component="span" sx={{ minWidth: 0 }}>
      <Typography component="span" sx={{ display: "block" }}>
        {run.minutes !== null && <strong>{run.minutes} min</strong>}{" "}
        <RunName run={run} />
      </Typography>
      {treadmillSpeeds(run).map((step) => (
        <Typography
          key={speedLabel(step)}
          component="span"
          variant="body2"
          sx={{ display: "block" }}
        >
          {speedLabel(step)}
          {paceLabel(step) && ", "}
          <Box
            component="span"
            sx={{ color: "text.secondary", whiteSpace: "nowrap" }}
          >
            {paceLabel(step)}
          </Box>
        </Typography>
      ))}
      {run.kilometers !== null && (
        <Typography
          component="span"
          variant="body2"
          sx={{ display: "block", color: "text.secondary" }}
        >
          About {run.kilometers} km
        </Typography>
      )}
    </Box>
  );
}

/** One run as a line. Its steps open under it, when it has more than one. */
function RunLine({ run, today }: { run: PlannedRun; today: string }) {
  const id = React.useId();
  if (!hasSteps(run))
    return (
      <DayLine date={run.date} today={today}>
        <RunWords run={run} />
      </DayLine>
    );
  return (
    <Accordion
      disableGutters
      elevation={0}
      square
      aria-current={run.date === today ? "date" : undefined}
      slotProps={{
        heading: { component: "h4" },
        transition: { mountOnEnter: true },
      }}
      sx={{
        border: 0,
        // The theme pads an accordion 4 px, which put its day out of line.
        p: 0,
        borderTop: 1,
        borderColor: "divider",
        bgcolor: run.date === today ? "action.selected" : "transparent",
        backgroundImage: "none",
        "&::before": { display: "none" },
      }}
    >
      <AccordionSummary
        expandIcon={<ExpandMoreIcon />}
        id={`${id}-header`}
        aria-controls={`${id}-content`}
        sx={{ px: 1, "& .MuiAccordionSummary-content": { my: 1, minWidth: 0 } }}
      >
        <DayLabel date={run.date} today={today} />
        <RunWords run={run} />
      </AccordionSummary>
      <AccordionDetails sx={{ px: 1, pt: 0 }}>
        <Steps sets={run.sets} />
      </AccordionDetails>
    </Accordion>
  );
}

/** Each value stays on one line on a phone. The headings may wrap. */
/**
 * A table fits a 375 px phone inside the section box: the outer cells line up
 * with the text around the table, the gaps between columns narrow, and a
 * value stays on one line.
 */
const TABLE_FIT = {
  "& th, & td": { px: { xs: 0.5, sm: 1 } },
  "& td": { whiteSpace: "nowrap" },
  // By position, never by type: a row that starts with a header cell has
  // one th, which is the first and the last of its type. ":not(* + *)" is
  // the first child. Emotion logs an error for ":first-child" itself.
  "& tr > :not(* + *)": { pl: 0 },
  "& tr > :last-child": { pr: 0 },
};

function SubPart({
  title,
  children,
}: {
  title: string;
  children: React.ReactNode;
}) {
  return (
    <Accordion
      disableGutters
      variant="outlined"
      slotProps={{
        heading: { component: "h3" },
        transition: { mountOnEnter: true },
      }}
    >
      <AccordionSummary expandIcon={<ExpandMoreIcon />}>
        <Typography component="span" sx={{ fontWeight: 600 }}>
          {title}
        </Typography>
      </AccordionSummary>
      <AccordionDetails sx={{ pt: 0 }}>{children}</AccordionDetails>
    </Accordion>
  );
}

/** "1 run", "2 runs". */
const count = (n: number, one: string) => `${n} ${n === 1 ? one : `${one}s`}`;

/**
 * Whether the calendar's own text is behind his VDOT today. The server counts
 * the runs. His watch gets the calendar's text, so it shows the calendar's
 * numbers until they are rewritten there. A copy of the site that writes the
 * calendar says so, and says when its last write failed.
 */
function calendarLag(
  behind: CalendarLag,
  vdot: string | number,
  write: CalendarWrite | null,
): string {
  const { was, gives } = behind;
  if (!was || !gives)
    return `The calendar's paces match your VDOT today, ${vdot}.${write ? " This site writes them there when your VDOT or your incline changes." : ""}`;
  const lag = `The calendar still has ${atSpeed(was)} on ${count(behind.runs, "run")} from today on. Your VDOT today, ${vdot}, gives ${atSpeed(gives)}. This page shows the new numbers. Your watch shows the calendar's.`;
  if (!write) return lag;
  return write.failed
    ? `${lag} The last write to the calendar did not finish: ${write.failed}`
    : `${lag} This site starts writing the new numbers to the calendar within 10 minutes of a change.`;
}

/** "Easy at 9.0 to 8.0 km/h", or "Run 400 in 111 s at 12.5 km/h". */
const atSpeed = (step: PlannedStep) =>
  `${step.zone === "E" ? "Easy" : stepText(step)} at ${speedLabel(step)}`;

function Details({
  weeks,
  runs,
  behind,
  write,
  summary,
  today,
  incline,
}: {
  weeks: PlanWeek[];
  runs: PlannedRun[];
  behind: CalendarLag | null;
  write: CalendarWrite | null;
  summary: Summary;
  today: string;
  incline: number | null;
}) {
  const levels = planLevels(weeks);
  // "a", "a and b", "a, b, and c".
  const inWords = (items: string[]) =>
    items.length < 3
      ? items.join(" and ")
      : `${items.slice(0, -1).join(", ")}, and ${items[items.length - 1]}`;
  // Daniels holds a level at least 4 weeks. The calendar may hold one for fewer.
  const short = levels
    .filter(({ first, last }) => last.number - first.number < 3)
    .map(({ first, last }) =>
      first === last
        ? `week ${first.number}`
        : `weeks ${first.number} to ${last.number}`,
    );
  const basis = basisOf(summary.anchor);
  // The worked example is his Easy band today, so it moves with his VDOT.
  const grade = summary.settings.treadmillGradePercent ?? DEFAULT_GRADE_PERCENT;
  const factor = Number((1 + (COST_RATIO * grade) / 100).toFixed(3));
  const easyBand = bandRow(paceRows(summary), "E");
  // The road speed the server's distance estimate counts an Easy step at,
  // to the one decimal a run's own estimate prints.
  const middle = easyBand
    ? Number(
        (
          (3600 / easyBand.fastSecPerKm + 3600 / easyBand.slowSecPerKm) /
          2
        ).toFixed(1),
      )
    : null;
  // The paces of the runs still to come. A finished plan lists what it held.
  const ahead = runsFrom(runs, today);
  const paces = planPaces(ahead.length > 0 ? ahead : runs);
  const vdot = summary.anchor?.vdot?.toFixed(1) ?? summary.settings.startVdot;
  return (
    <>
      <SubPart title="How the mileage climbs">
        <Table size="small" aria-label="How the mileage climbs" sx={TABLE_FIT}>
          <TableHead>
            <TableRow>
              <TableCell>Weeks</TableCell>
              <TableCell>From</TableCell>
              <TableCell align="right">Average time a week</TableCell>
              <TableCell align="right">About, km a week</TableCell>
            </TableRow>
          </TableHead>
          <TableBody>
            {levels.map(({ first, last, minutes, kilometers }) => (
              <TableRow key={first.start}>
                <TableCell>
                  {first === last
                    ? first.number
                    : `${first.number} to ${last.number}`}
                </TableCell>
                <TableCell>
                  {shortDay(first.start)} {first.start.slice(0, 4)}
                </TableCell>
                <TableCell align="right">{duration(minutes)}</TableCell>
                <TableCell align="right">{Math.round(kilometers)}</TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </SubPart>
      <SubPart title="Paces on the calendar">
        <Table size="small" aria-label="Paces from today on" sx={TABLE_FIT}>
          <TableHead>
            <TableRow>
              <TableCell>Run</TableCell>
              <TableCell>{beltHead(incline)}</TableCell>
              <TableCell>Pace, min/km</TableCell>
            </TableRow>
          </TableHead>
          <TableBody>
            {paces.map(({ name, step }) => (
              <TableRow key={`${speedLabel(step)} ${paceLabel(step)}`}>
                <TableCell>{name}</TableCell>
                <TableCell>{speedLabel(step)?.replace(" km/h", "")}</TableCell>
                <TableCell>{paceLabel(step)?.replace("/km", "")}</TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
        {behind && (
          <Typography variant="body2" sx={{ mt: 1 }}>
            {calendarLag(behind, vdot, write)} Fitness from: {basis.words}.
          </Typography>
        )}
        {behind && behind.unknownSteps > 0 && (
          <Typography variant="body2">
            {count(behind.unknownSteps, "step")} from today on{" "}
            {behind.unknownSteps === 1 ? "has" : "have"} a name this page does
            not know, and {behind.unknownSteps === 1 ? "keeps" : "keep"} the
            calendar's numbers.
          </Typography>
        )}
      </SubPart>
      <SubPart title="Rules, sources, and arithmetic">
        <Typography component="ul" variant="body2" sx={{ pl: 2.5, m: 0 }}>
          <li>
            Run times come from Daniels' weekly tables wherever a table gives a
            time (4th ed. ch. 12, 3rd ed. ch. 10).
          </li>
          <li>
            A step up adds at most 1.6 km (1 mile) for each run in the week, and
            at most 16 km (10 miles). Each level holds at least 4 weeks (V.O2
            video).
            {short.length > 0 &&
              ` The calendar holds these levels for fewer: ${inWords(short)}.`}
          </li>
          <li>
            Daniels names each week's quality sessions Q1, Q2, and Q3. Q1 is the
            long run, usually Sunday. Q2 and Q3 sit on Tuesday and Friday, one
            of the two pairs of days he calls best, with two E days between them
            (3rd ed. p. 168).
          </li>
          <li>
            Phase I has no demanding Q session. Each is a Q session only because
            it holds more than an E run: a long or Mod run, strides, or R 200s
            (4th ed. p. 184). Phase II is a weekly long run and two R workouts
            (4th ed. p. 179).
          </li>
          <li>
            Every other day is an E day: an E run of at least 30 minutes. An E
            day may be no running when the week reaches its mileage without it
            (4th ed. p. 181). A day with no run on the calendar is one of those.
          </li>
          <li>
            Strides (ST) are 15 to 20 s, light and quick, with full recovery, on
            the flat or up a gradual hill. In phase II he adds 6 to 8 strides to
            the E day after the long run and to two other E days (3rd ed. p.
            168).
          </li>
          <li>
            Mod is about 12 to 19 s per km (20 to 30 s per mile) faster than
            your typical E and L pace (4th ed. pp. 181 and 184). He gives no
            number for typical. This page takes the middle of your E band, which
            is the site's reading. The 4th edition writes Mod where the 3rd
            edition's tables wrote M.
          </li>
          <li>
            Every second or third week he allows a fourth Q session, a repeat of
            Q1 (3rd ed. p. 168). The calendar holds none.
          </li>
          <li>
            Phase I adds light resistance or circuit training, done after the
            run or several hours before it (4th ed. p. 179). It is off the
            calendar.
          </li>
          <li>
            The long run never passes 150 minutes or 25% of the week. R work
            stays under 5% of the week or 8 km, I under 8% or 10 km, and T under
            10% (3rd ed. p. 243).
          </li>
          <li>
            The 3rd edition's 45 and 60 mile tables give miles. The calendar
            turns each into minutes at your E pace.
          </li>
          <li>
            Treadmill km/h is at {grade}% incline: 3,600 divided by the road
            pace in seconds per km, then by {factor}.
            {easyBand &&
              ` ${minutes(easyBand.fastSecPerKm)} per km is ${easyBand.fastSecPerKm} seconds: 3,600 ÷ ${easyBand.fastSecPerKm} ÷ ${factor} = ${easyBand.kmhHigh.toFixed(1)} km/h.`}{" "}
            Each 1% of incline costs {COST_RATIO}% by the ACSM running equation
            (0.9 ÷ 0.2), the rule the Calculators tab uses. On the treadmill a
            repetition ends on its time. A repetition runs at one belt speed,
            the slow end of R. Its name gives the time at that speed.
          </li>
          <li>
            Distance is an estimate: each step's time at the speed halfway
            between the two ends of its pace.
            {middle !== null &&
              ` For Easy that is ${middle.toFixed(1)} km/h on the road, so 60 minutes is about ${middle} km.`}
          </li>
        </Typography>
        <Typography component="ul" variant="body2" sx={{ pl: 2.5, mt: 1 }}>
          {SOURCES.map((s) => (
            <li key={s.url}>
              <Link href={s.url} target="_blank" rel="noopener noreferrer">
                {s.label}
              </Link>
            </li>
          ))}
        </Typography>
      </SubPart>
      <Typography variant="body2" sx={{ mt: 1 }}>
        <Link href={NOTION_PLAN} target="_blank" rel="noopener noreferrer">
          Open the plan in Notion
        </Link>
      </Typography>
    </>
  );
}
