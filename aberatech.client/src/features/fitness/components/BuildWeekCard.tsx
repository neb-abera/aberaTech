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
  MAX_STEP_MILES,
  MILE_METERS,
  MIN_RUN_MINUTES,
  nextMonday,
} from "../core/buildWeek";
import { formatSeconds } from "../core/format";
import { useInPart } from "./Part";

function pace(secPerMile: number): string {
  return `${formatSeconds(secPerMile)}/mi`;
}

function minutesLabel(minutes: number): string {
  const whole = Math.round(minutes);
  return whole >= 60
    ? `${Math.floor(whole / 60)} h ${String(whole % 60).padStart(2, "0")} min`
    : `${whole} min`;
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

/**
 * The week while weekly mileage builds toward a Daniels plan: Daniels' rule
 * for raising mileage and a week shaped like phase I of his 1,500 m to
 * 2-mile plan, at Easy pace from the VDOT on file.
 */
export default function BuildWeekCard({ summary }: { summary: Summary }) {
  const inPart = useInPart();
  const easyBand = summary.trainingPaces.find((p) => p.zone === "E");
  const easy: [number, number] | null = easyBand
    ? [
        (easyBand.fastSecPerKm * MILE_METERS) / 1000,
        (easyBand.slowSecPerKm * MILE_METERS) / 1000,
      ]
    : null;
  const loggedHours = summary.measuredDose?.runningHours ?? 0;
  const estimate =
    easy && loggedHours > 0
      ? Math.round((loggedHours * 3600) / ((easy[0] + easy[1]) / 2))
      : null;
  const loggedMiles =
    estimate !== null && estimate >= 3 ? String(estimate) : "20";
  const [milesText, setMilesText] = React.useState(loggedMiles);
  const [runsText, setRunsText] = React.useState("5");
  const basis = basisOf(summary.anchor);

  const miles = Number(milesText);
  const runs = Number(runsText);
  let plan: BuildPlan | null = null;
  let error: string | null = null;
  if (!easy) {
    error = "No Easy pace on file. Enter a race or a VDOT first.";
  } else if (!Number.isFinite(miles) || miles < 3 || miles > 150) {
    error = "Miles a week: 3 to 150.";
  } else if (!Number.isInteger(runs) || runs < 3 || runs > 7) {
    error = "Runs a week: 3 to 7.";
  } else {
    plan = buildWeek({ miles, runs, easy, start: nextMonday(new Date()) });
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
          Build the week to 45 miles, then run Daniels' 45-mile 1,500 m to
          2-mile plan. Paces come from your VDOT{" "}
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
          <TextField
            label="Miles a week now"
            value={milesText}
            onChange={(e) => setMilesText(e.target.value)}
            size="small"
            helperText={
              estimate !== null
                ? `About ${estimate} mi: your logged ${loggedHours.toFixed(1)} h a week at the middle of Easy pace`
                : "Your current weekly miles"
            }
            slotProps={{ htmlInput: { inputMode: "decimal" } }}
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
              setMilesText(loggedMiles);
              setRunsText("5");
            }}
            disabled={milesText === loggedMiles && runsText === "5"}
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
        title={`This week: ${plan.miles} miles on ${plan.runs} runs`}
        open
      >
        <Table size="small" aria-label="This week">
          <TableHead>
            <TableRow>
              <TableCell>Day</TableCell>
              <TableCell>Run</TableCell>
              <TableCell align="right">Miles</TableCell>
              <TableCell align="right">Time</TableCell>
            </TableRow>
          </TableHead>
          <TableBody>
            {plan.days.map((d) => (
              <TableRow key={d.day}>
                <TableCell>{d.day}</TableCell>
                <TableCell>{d.session}</TableCell>
                <TableCell align="right">
                  {d.miles > 0 ? d.miles.toFixed(1) : ""}
                </TableCell>
                <TableCell align="right">
                  {d.minutes > 0 ? minutesLabel(d.minutes) : ""}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
        <Typography variant="body2" sx={{ mt: 1 }}>
          Easy (E) pace: about {pace(plan.easySecPerMile)}. Strides (ST): 15 to
          20 seconds light and quick, with full recovery between. In weeks 4 and
          6 of each 6 weeks (Table 12.1), the long run becomes 40 minutes
          moderate (Mod) at {pace(plan.modSecPerMile[0])} to{" "}
          {pace(plan.modSecPerMile[1])}.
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
            Next step: {next.miles} miles a week from {weekLabel(next.starts)}.
          </Typography>
        )}
      </Section>
      <Section title="The climb to 45 and 60 miles">
        <Table size="small" aria-label="The climb">
          <TableHead>
            <TableRow>
              <TableCell>Week</TableCell>
              <TableCell>Starts</TableCell>
              <TableCell align="right">Miles a week</TableCell>
              <TableCell>Then</TableCell>
            </TableRow>
          </TableHead>
          <TableBody>
            {plan.ladder.map((s) => (
              <TableRow key={s.week}>
                <TableCell>{s.week}</TableCell>
                <TableCell>{weekLabel(s.starts)}</TableCell>
                <TableCell align="right">{s.miles}</TableCell>
                <TableCell>
                  {s.opens ? `Ready for Daniels' ${s.opens}-mile plan` : ""}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
        <Typography variant="body2" sx={{ mt: 1 }}>
          Each step adds {plan.stepMiles} miles, one for each run in the week,
          and holds {HOLD_WEEKS} weeks before the next.
        </Typography>
      </Section>
      <Section title="The rules and where they come from">
        <Typography component="ul" variant="body2" sx={{ pl: 2.5, m: 0 }}>
          <li>
            Raise the week by as many miles as runs in it, at most{" "}
            {MAX_STEP_MILES}. Hold each level at least {HOLD_WEEKS} weeks.
            Daniels calls the 10% a week rule one of the dumbest he has heard
            (V.O2 video).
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
            The long run is 30% of the week at 40 miles or less and 25% above,
            never over 150 minutes (3rd ed. p. 243).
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
            Long run: {plan.miles} mi × {Math.round(plan.longShare * 100)}% ={" "}
            {(plan.miles * plan.longShare).toFixed(1)} mi
            {plan.longCapped
              ? `, held to 150 min at ${pace(plan.easySecPerMile)}: ${plan.longMiles.toFixed(1)} mi`
              : ""}
            .
          </li>
          <li>
            Other runs: ({plan.miles} − {plan.longMiles.toFixed(1)}) ÷{" "}
            {plan.runs - 1} = {plan.otherMiles.toFixed(1)} mi each, at{" "}
            {pace(plan.easySecPerMile)} = {minutesLabel(plan.otherMinutes)}.
          </li>
          <li>
            Easy pace is the middle of your E band. Mod is that pace less 20 to
            30 seconds a mile.
          </li>
        </Typography>
      </Section>
    </>
  );
}
