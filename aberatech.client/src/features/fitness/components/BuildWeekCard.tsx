import Accordion from "@mui/material/Accordion";
import AccordionDetails from "@mui/material/AccordionDetails";
import AccordionSummary from "@mui/material/AccordionSummary";
import Alert from "@mui/material/Alert";
import Button from "@mui/material/Button";
import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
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
import type { Summary } from "../core/api";
import { basisOf, longDate } from "../core/basis";
import {
  type BuildPlan,
  buildWeek,
  HOLD_WEEKS,
  KM_PER_MILE,
  LONG_SHARE_CHANGE_KM,
  MAX_STEP_KM,
  MIN_RUN_MINUTES,
  MOD_FASTER_SECONDS,
  nextMonday,
  PLAN_LEVELS,
  planKm,
  WEEK_KM,
  WEEK_RANGE,
} from "../core/buildWeek";
import { formatPace } from "../core/format";
import { useInPart } from "./Part";
import UnitField from "./UnitField";

function minutesLabel(minutes: number): string {
  const whole = Math.round(minutes);
  return whole >= 60
    ? `${Math.floor(whole / 60)} h ${String(whole % 60).padStart(2, "0")} min`
    : `${whole} min`;
}

/** A Daniels plan by its week: "72 km (45 miles)". */
function planLabel(miles: number): string {
  return `${Math.round(planKm(miles))} km (${miles} miles)`;
}

function weekLabel(iso: string): string {
  return longDate(iso);
}

const SOURCES = [
  {
    label: "Jack Daniels, Increasing weekly mileage (V.O2, 17 Jul 2015)",
    url: "https://www.youtube.com/watch?v=wnEI8MPVOas",
  },
  {
    label: "Daniels' Running Formula, 4th ed. (2021), ch. 12, preview",
    url: "https://books.google.com/books?id=lSwOEAAAQBAJ",
  },
  {
    label: "Daniels' Running Formula, 3rd ed. (2014), p. 243, preview",
    url: "https://books.google.com/books?id=ovN6DwAAQBAJ",
  },
];

/** The week the card opens at when the log has no running hours. */
const DEFAULT_WEEK_KM = 32;

/**
 * The week while weekly mileage builds toward a Daniels plan: Daniels' rule
 * for raising mileage and a week shaped like phase I of his 1,500 m to
 * 2-mile plan, at Easy pace from the VDOT on file.
 */
export default function BuildWeekCard({ summary }: { summary: Summary }) {
  const inPart = useInPart();
  const easyBand = summary.trainingPaces.find((p) => p.zone === "E");
  const easy: [number, number] | null = easyBand
    ? [easyBand.fastSecPerKm, easyBand.slowSecPerKm]
    : null;
  const loggedHours = summary.measuredDose?.runningHours ?? 0;
  const estimate =
    easy && loggedHours > 0
      ? Math.round((loggedHours * 3600) / ((easy[0] + easy[1]) / 2))
      : null;
  const loggedKm =
    estimate !== null && estimate >= WEEK_KM[0] ? estimate : DEFAULT_WEEK_KM;
  const [km, setKm] = React.useState<number | null>(loggedKm);
  const [runsText, setRunsText] = React.useState("5");
  const basis = basisOf(summary.anchor);

  const runs = Number(runsText);
  let plan: BuildPlan | null = null;
  let error: string | null = null;
  if (!easy) {
    error = "No Easy pace on file. Enter a race or a VDOT first.";
  } else if (km === null || !(km >= WEEK_KM[0] && km <= WEEK_KM[1])) {
    error = WEEK_RANGE;
  } else if (!Number.isInteger(runs) || runs < 3 || runs > 7) {
    error = "Runs a week: 3 to 7.";
  } else {
    plan = buildWeek({ km, runs, easy, start: nextMonday(new Date()) });
  }

  return (
    <Card
      variant="outlined"
      component="section"
      aria-label={inPart ? undefined : "Mileage build"}
    >
      <CardContent>
        {!inPart && (
          <Typography variant="h6">
            Mileage build toward a Daniels plan
          </Typography>
        )}
        <Typography variant="body2" sx={{ color: "text.secondary", mb: 2 }}>
          Build the week to {planLabel(PLAN_LEVELS[0])}, then run Daniels' 1,500
          m to 2-mile plan for that week. Paces come from your VDOT{" "}
          {summary.anchor?.vdot?.toFixed(1) ?? summary.settings.startVdot}.
          Fitness from: {basis.words}.
          {basis.link && (
            <>
              {" "}
              <Link href={basis.link} target="_blank" rel="noopener noreferrer">
                Open the run in the log
              </Link>
              .
            </>
          )}
        </Typography>
        <Stack
          direction="row"
          sx={{ mb: 2, alignItems: "flex-start", flexWrap: "wrap", gap: 2 }}
        >
          <UnitField
            label="Distance a week now"
            quantity="distance"
            value={km}
            onChange={setKm}
            size="small"
            helperText={
              estimate !== null
                ? `About ${estimate} km: your logged ${loggedHours.toFixed(1)} h a week at the middle of Easy pace`
                : "Your current week"
            }
          />
          <TextField
            label="Runs a week"
            value={runsText}
            onChange={(e) => setRunsText(e.target.value)}
            size="small"
            helperText="3 to 7"
            slotProps={{ htmlInput: { inputMode: "numeric" } }}
          />
          <Button
            variant="outlined"
            onClick={() => {
              setKm(loggedKm);
              setRunsText("5");
            }}
            disabled={km === loggedKm && runsText === "5"}
          >
            Reset to my logged week
          </Button>
        </Stack>
        {error && <Alert severity="warning">{error}</Alert>}
        {plan && <Sections plan={plan} />}
      </CardContent>
    </Card>
  );
}

function Section({
  title,
  open,
  children,
}: {
  title: string;
  open?: boolean;
  children: React.ReactNode;
}) {
  return (
    <Accordion defaultExpanded={open} disableGutters variant="outlined">
      <AccordionSummary expandIcon={<span aria-hidden="true">▾</span>}>
        <Typography variant="subtitle2" component="h3">
          {title}
        </Typography>
      </AccordionSummary>
      <AccordionDetails>{children}</AccordionDetails>
    </Accordion>
  );
}

function Sections({ plan }: { plan: BuildPlan }) {
  const next = plan.ladder[1];
  return (
    <>
      <Section
        title={`This week: ${Number(plan.km.toFixed(1))} km on ${plan.runs} runs`}
        open
      >
        <Table size="small" aria-label="This week">
          <TableHead>
            <TableRow>
              <TableCell>Day</TableCell>
              <TableCell>Run</TableCell>
              <TableCell align="right">Km</TableCell>
              <TableCell align="right">Time</TableCell>
            </TableRow>
          </TableHead>
          <TableBody>
            {plan.days.map((d) => (
              <TableRow key={d.day}>
                <TableCell>{d.day}</TableCell>
                <TableCell>{d.session}</TableCell>
                <TableCell align="right">
                  {d.km > 0 ? d.km.toFixed(1) : ""}
                </TableCell>
                <TableCell align="right">
                  {d.minutes > 0 ? minutesLabel(d.minutes) : ""}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
        <Typography variant="body2" sx={{ mt: 1 }}>
          Easy (E) pace: about {formatPace(plan.easySecPerKm)}. Strides (ST): 15
          to 20 seconds light and quick, with full recovery between. In weeks 4
          and 6 of each 6 weeks (Table 12.1), the long run becomes 40 minutes
          moderate (Mod) at {formatPace(plan.modSecPerKm[0])} to{" "}
          {formatPace(plan.modSecPerKm[1])}.
        </Typography>
        {plan.longCapped && (
          <Typography variant="body2" sx={{ mt: 1 }}>
            The long run stops at 150 minutes, Daniels' limit.
          </Typography>
        )}
        {plan.shortRuns && (
          <Alert severity="info" sx={{ mt: 1 }}>
            The runs other than the long run come to{" "}
            {minutesLabel(plan.otherMinutes)}. Daniels sets {MIN_RUN_MINUTES}{" "}
            minutes as the least. Run fewer days a week until the mileage grows.
          </Alert>
        )}
        {next && (
          <Typography variant="body2" sx={{ mt: 1 }}>
            Next step: {next.km} km a week from {weekLabel(next.starts)}.
          </Typography>
        )}
      </Section>
      <Section
        title={`The climb to ${PLAN_LEVELS.map((p) => Math.round(planKm(p))).join(" and ")} km`}
      >
        <Table size="small" aria-label="The climb">
          <TableHead>
            <TableRow>
              <TableCell>Week</TableCell>
              <TableCell>Starts</TableCell>
              <TableCell align="right">Km a week</TableCell>
              <TableCell>Then</TableCell>
            </TableRow>
          </TableHead>
          <TableBody>
            {plan.ladder.map((s) => (
              <TableRow key={s.week}>
                <TableCell>{s.week}</TableCell>
                <TableCell>{weekLabel(s.starts)}</TableCell>
                <TableCell align="right">{s.km}</TableCell>
                <TableCell>
                  {s.opens
                    ? `Ready for Daniels' ${planLabel(s.opens)} plan`
                    : ""}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
        <Typography variant="body2" sx={{ mt: 1 }}>
          Each step adds {plan.stepKm.toFixed(1)} km, {KM_PER_MILE.toFixed(1)}{" "}
          km for each run in the week, and holds {HOLD_WEEKS} weeks before the
          next.
        </Typography>
      </Section>
      <Section title="The rules and where they come from">
        <Typography component="ul" variant="body2" sx={{ pl: 2.5, m: 0 }}>
          <li>
            Raise the week by {KM_PER_MILE.toFixed(1)} km (1 mile) for each run
            in it, at most {MAX_STEP_KM.toFixed(0)} km (10 miles). Hold each
            level at least {HOLD_WEEKS} weeks. Daniels calls the 10% a week rule
            one of the dumbest he has heard (V.O2 video).
          </li>
          <li>
            The week has three quality (Q) days. Q1 is the long run, on Sunday.
            Q2 and Q3 go Monday and Thursday, or Tuesday and Friday on 4 runs or
            fewer, with two easy days between. An easy day may be no running
            (4th ed. p. 181).
          </li>
          <li>
            In phase I, Q2 and Q3 are easy runs with strides (4th ed. Table
            12.1, weeks 1 to 6). Repetitions, intervals, and threshold work
            start in phases II and III of the plan itself.
          </li>
          <li>
            The long run is 30% of the week at {LONG_SHARE_CHANGE_KM} km (40
            miles) or less and 25% above, never over 150 minutes (3rd ed. p.
            243).
          </li>
          <li>
            Any run other than a Q day lasts at least {MIN_RUN_MINUTES} minutes
            (4th ed. p. 181).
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
      </Section>
      <Section title="The arithmetic">
        <Typography component="ul" variant="body2" sx={{ pl: 2.5, m: 0 }}>
          <li>
            Long run: {plan.km.toFixed(1)} km ×{" "}
            {Math.round(plan.longShare * 100)}% ={" "}
            {(plan.km * plan.longShare).toFixed(1)} km
            {plan.longCapped
              ? `, held to 150 min at ${formatPace(plan.easySecPerKm)}: ${plan.longKm.toFixed(1)} km`
              : ""}
            .
          </li>
          <li>
            Other runs: ({plan.km.toFixed(1)} − {plan.longKm.toFixed(1)}) ÷{" "}
            {plan.runs - 1} = {plan.otherKm.toFixed(1)} km each, at{" "}
            {formatPace(plan.easySecPerKm)} = {minutesLabel(plan.otherMinutes)}.
          </li>
          <li>
            Easy pace is the middle of your E band. Mod is that pace less{" "}
            {MOD_FASTER_SECONDS.map((s) => Math.round(s)).join(" to ")} seconds
            a km. Daniels writes it as 20 to 30 seconds a mile.
          </li>
        </Typography>
      </Section>
    </>
  );
}
