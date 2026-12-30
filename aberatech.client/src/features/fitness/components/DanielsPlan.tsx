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
import type { Summary } from "../core/api";
import { basisOf } from "../core/basis";
import { formatPace } from "../core/format";
import {
  addDays,
  dayName,
  duration,
  hasSteps,
  localToday,
  type PlannedRun,
  type PlannedSet,
  type PlanWeek,
  paceLabel,
  planLevels,
  planPaces,
  planWeeks,
  type RunPlan,
  shortDay,
  speedLabel,
  speedName,
  stepLabel,
  treadmillSpeeds,
  weekFor,
} from "../core/runPlan";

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
 * Neb, 2026-12-29.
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

  return (
    <Box component="section" aria-labelledby={heading}>
      <Typography id={heading} variant="h6" component="h2" sx={{ mb: 1 }}>
        Daniels plan
      </Typography>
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
        <Plan runs={plan.runs} summary={summary} today={today} />
      )}
    </Box>
  );
}

function Plan({
  runs,
  summary,
  today,
}: {
  runs: PlannedRun[];
  summary: Summary;
  today: string;
}) {
  const weeks = React.useMemo(() => planWeeks(runs), [runs]);
  const [picked, setPicked] = React.useState<string | null>(null);
  const current = weekFor(weeks, today);
  const shown = weeks.find((w) => w.start === picked) ?? current;
  if (!shown || !current) return null;

  return (
    <>
      <Box
        sx={{
          display: "grid",
          gap: 2,
          gridTemplateColumns: { xs: "minmax(0, 1fr)", md: "5fr 7fr" },
          alignItems: "start",
          mb: 1,
        }}
      >
        <Today runs={runs} today={today} />
        <Week
          week={shown}
          total={weeks.length}
          today={today}
          current={current}
          onMove={(by) =>
            setPicked(weeks[shown.number - 1 + by]?.start ?? shown.start)
          }
          onCurrent={() => setPicked(null)}
        />
      </Box>
      <Details weeks={weeks} runs={runs} summary={summary} />
    </>
  );
}

/** "Today, Tuesday 5 January", "Tomorrow, …", or the day alone. */
function relativeDay(date: string, today: string): string {
  if (date === today) return `Today, ${dayName(date)}`;
  if (date === addDays(today, 1)) return `Tomorrow, ${dayName(date)}`;
  return dayName(date);
}

function Today({ runs, today }: { runs: PlannedRun[]; today: string }) {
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
              ? `No run today, ${dayName(today)}. Next:`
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

function RunInFull({ run }: { run: PlannedRun }) {
  const speeds = treadmillSpeeds(run);
  return (
    <div>
      <Typography variant="h6" component="h3">
        {run.kind}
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
            {[speedName(step), paceLabel(step)].filter(Boolean).join(", ")}
          </Typography>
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
  onMove,
  onCurrent,
}: {
  week: PlanWeek;
  total: number;
  today: string;
  current: PlanWeek;
  onMove: (by: number) => void;
  onCurrent: () => void;
}) {
  const days = Array.from({ length: 7 }, (_, i) => addDays(week.start, i));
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
              {week.runs.length === 1 ? "run" : "runs"}, about{" "}
              {Math.round(week.kilometers)} km
            </Typography>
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
        {/* Keyed by week, so a day opened in one week is closed in the next. */}
        <Box key={week.start} sx={{ mt: 1 }}>
          {days.map((date) => {
            const runs = week.runs.filter((r) => r.date === date);
            return runs.length === 0 ? (
              <DayLine key={date} date={date} today={today}>
                <Typography sx={{ color: "text.secondary" }}>Rest</Typography>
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
        <Box component="span" sx={{ display: "block", color: "primary.main" }}>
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
        {run.minutes !== null && <strong>{run.minutes} min</strong>} {run.kind}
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
const TABLE_FIT = { "& th, & td": { px: 1 }, "& td": { whiteSpace: "nowrap" } };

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

function Details({
  weeks,
  runs,
  summary,
}: {
  weeks: PlanWeek[];
  runs: PlannedRun[];
  summary: Summary;
}) {
  const levels = planLevels(weeks);
  const easy = summary.trainingPaces.find((p) => p.zone === "E");
  const basis = basisOf(summary.anchor);
  const paces = planPaces(runs);
  const slowest = paces[0]?.step;
  // The calendar and the server each round to a second, so 2 s apart is a match.
  const matches =
    easy &&
    slowest &&
    Math.abs((slowest.paceFast ?? 0) - easy.fastSecPerKm) <= 2 &&
    Math.abs((slowest.paceSlow ?? 0) - easy.slowSecPerKm) <= 2;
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
      <SubPart title="Your paces per km">
        <Table size="small" aria-label="Your paces per km" sx={TABLE_FIT}>
          <TableHead>
            <TableRow>
              <TableCell>Run</TableCell>
              <TableCell>Treadmill, km/h</TableCell>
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
        {easy && (
          <Typography variant="body2" sx={{ mt: 1 }}>
            {matches
              ? `The calendar's paces match your VDOT today, ${vdot}.`
              : `These are the paces on the calendar. Your VDOT today, ${vdot}, gives Easy ${formatPace(easy.fastSecPerKm)} to ${formatPace(easy.slowSecPerKm)}.`}{" "}
            Fitness from: {basis.words}.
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
          </li>
          <li>
            The week has three quality days: the long run on Sunday, then
            Tuesday and Friday. The other days are easy runs or rest.
          </li>
          <li>An easy run lasts at least 30 minutes (4th ed. p. 181).</li>
          <li>The long run never passes 150 minutes (3rd ed. p. 243).</li>
          <li>
            Treadmill km/h is 3,600 divided by the pace in seconds per km. 6:06
            per km is 366 seconds: 3,600 ÷ 366 = 9.8 km/h.
          </li>
          <li>
            Distance is an estimate: each step's time at the middle of its pace.
            60 minutes at 6:41 per km is about 9 km.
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
