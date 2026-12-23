import Alert from "@mui/material/Alert";
import Box from "@mui/material/Box";
import Button from "@mui/material/Button";
import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
import Chip from "@mui/material/Chip";
import CircularProgress from "@mui/material/CircularProgress";
import Grid from "@mui/material/Grid";
import Stack from "@mui/material/Stack";
import Tab from "@mui/material/Tab";
import Tabs from "@mui/material/Tabs";
import Typography from "@mui/material/Typography";
import * as React from "react";
import { useSearchParams } from "react-router";
import PaceScaleCard from "../../pace/components/PaceScaleCard";
import SignInToSee from "../../progress/components/SignInToSee";
import TrainingPlanPanel from "../../training-plan/components/TrainingPlanPanel";
import {
  ApiError,
  type FitnessMe,
  fetchMe,
  fetchSummary,
  type Summary,
} from "../core/api";
import { formatPace, kgToLb } from "../core/format";
import BenchmarksCard from "./BenchmarksCard";
import BuildWeekCard from "./BuildWeekCard";
import { AerobicTrendChart } from "./charts";
import DataPanel from "./DataPanel";
import DigestCard from "./DigestCard";
import DurabilityCard from "./DurabilityCard";
import EffortsCard from "./EffortsCard";
import GoalsPanel from "./GoalsPanel";
import LessonsCard from "./LessonsCard";
import OutlookCard from "./OutlookCard";
import PaceCalculatorCard from "./PaceCalculatorCard";
import Part from "./Part";
import PlacesCard from "./PlacesCard";
import PlanResearchCard from "./PlanResearchCard";
import ProjectionPanel from "./ProjectionPanel";
import ReadinessPanel from "./ReadinessPanel";
import RoutesCard from "./RoutesCard";
import SourcesPanel from "./SourcesPanel";
import TestProtocolCard from "./TestProtocolCard";
import ThresholdsCard from "./ThresholdsCard";
import TrainingDoseCard from "./TrainingDoseCard";
import TrainingPacesCard from "./TrainingPacesCard";
import TreadmillGradeCard from "./TreadmillGradeCard";

/** The tabs, in order. The slug is what goes in the URL. */
export const TAB_SLUGS: readonly string[] = [
  "goals",
  "training",
  "calculators",
  "data",
  "sources",
];

/**
 * Each tab's collapsible sections, in order. The first is open by default.
 * The slug goes in the address as `open`, so a link lands on a section.
 */
const PARTS: Readonly<Record<string, readonly string[]>> = {
  // Neb, 2026-12-22: his trends lead, the routes on his watch come second,
  // and the rest keep their order. He follows no plan yet (2026-12-17), so
  // the mileage build comes before the research and the Evoke plan is last.
  training: [
    "trends",
    "routes",
    "build",
    "research",
    "lessons",
    "outlook",
    "tests",
    "evoke",
  ],
  calculators: ["projection", "calculator", "paces", "scale", "benchmarks"],
  data: ["intake", "efforts", "places", "thresholds", "readiness"],
};

const PARTS_KEY = "fitness.openParts";

/**
 * Which sections are open. Every section starts collapsed, except the only
 * one on a tab. The owner's own choices, saved in this browser, come after.
 */
function initialParts(): Record<string, boolean> {
  const open: Record<string, boolean> = {};
  for (const [tab, parts] of Object.entries(PARTS)) {
    parts.forEach((part) => {
      open[`${tab}/${part}`] = parts.length === 1;
    });
  }
  try {
    const saved = JSON.parse(localStorage.getItem(PARTS_KEY) ?? "{}");
    if (saved && typeof saved === "object") {
      for (const [key, value] of Object.entries(saved)) {
        if (key in open && typeof value === "boolean") open[key] = value;
      }
    }
  } catch {
    // A bad saved value falls back to the defaults.
  }
  return open;
}

/** Slugs from earlier layouts, so an old link lands where its content went. */
export const FORMER_SLUGS: Readonly<Record<string, string>> = {
  plan: "training",
  dashboard: "training",
  pace: "calculators",
  forecast: "calculators",
  solve: "calculators",
  log: "data",
  readiness: "data",
};

/**
 * One tab's contents, mounted the first time it is opened and kept mounted
 * afterwards.
 *
 * Switching tabs used to unmount the panel, which threw away anything typed
 * and not yet saved: fill in an anchor race, glance at Predictions to check it,
 * come back to an empty field. Mounting lazily rather than all at once keeps
 * the first paint as cheap as it was, and mounting while visible means the
 * charts measure a real width.
 */
function Section({
  index,
  tab,
  visited,
  children,
}: {
  index: number;
  tab: number;
  visited: ReadonlySet<number>;
  children: React.ReactNode;
}) {
  if (!visited.has(index)) return null;
  return (
    <Box sx={{ display: tab === index ? "block" : "none" }}>{children}</Box>
  );
}

/**
 * The athlete's console: highlights and trends, the prediction calculator, the
 * data pipes, and the sources behind every number. Health data, so the whole
 * surface sits behind the owner sign-in.
 */
export default function FitnessPanel() {
  const [me, setMe] = React.useState<FitnessMe | null>(null);
  const [summary, setSummary] = React.useState<Summary | null>(null);
  const [failed, setFailed] = React.useState(false);
  const [staleError, setStaleError] = React.useState<string | null>(null);
  const [visited, setVisited] = React.useState<ReadonlySet<number>>(
    () => new Set<number>(),
  );
  const [params, setParams] = useSearchParams();

  // The open tab lives in the URL, so a reload comes back to where you were,
  // Back steps between sections, and a tab can be linked to at all.
  const requested = params.get("tab") ?? TAB_SLUGS[0];
  const tab = Math.max(
    0,
    TAB_SLUGS.indexOf(FORMER_SLUGS[requested] ?? requested),
  );

  const [openParts, setOpenParts] =
    React.useState<Record<string, boolean>>(initialParts);
  const linked = params.get("open");
  const slug = TAB_SLUGS[tab];

  // A section the address opens stays open when the address moves on, so a
  // link to the next section does not fold up the one being read above it.
  React.useEffect(() => {
    if (!linked) return;
    const key = `${slug}/${linked}`;
    setOpenParts((current) =>
      key in current && !current[key] ? { ...current, [key]: true } : current,
    );
  }, [slug, linked]);

  /** Open or close one section, remember it, and put an opened one in the address. */
  const togglePart = (key: string, open: boolean) => {
    setOpenParts((current) => {
      const next = { ...current, [key]: open };
      try {
        localStorage.setItem(PARTS_KEY, JSON.stringify(next));
      } catch {
        // Storage off: the choice lasts for this visit.
      }
      return next;
    });
    const updated = new URLSearchParams(params);
    if (open) updated.set("open", key.split("/")[1]);
    else if (updated.get("open") === key.split("/")[1]) updated.delete("open");
    setParams(updated, { replace: true });
  };

  /** Props for one section of the open tab's layout. */
  const part = (tabSlug: string, id: string) => {
    const key = `${tabSlug}/${id}`;
    return {
      id: `${tabSlug}-${id}`,
      open: (slug === tabSlug && linked === id) || (openParts[key] ?? false),
      onToggle: (open: boolean) => togglePart(key, open),
    };
  };

  const showTab = (next: number, open?: string) => {
    const updated = new URLSearchParams(params);
    updated.set("tab", TAB_SLUGS[next]);
    if (open) updated.set("open", open);
    else updated.delete("open");
    setParams(updated, { replace: false });
  };

  /** A goal page's link to a tool or a log on another tab. */
  const openTab = (slug: string, open?: string) => {
    const index = TAB_SLUGS.indexOf(slug);
    if (index >= 0) showTab(index, open);
  };

  /**
   * Refetch the numbers behind the dashboard.
   *
   * A failure here is only fatal before there is anything to show. Once the
   * console is on screen a failed refresh says so and leaves the page standing:
   * this used to set one latch that every render checked first, so a single
   * blip (or a session quietly expiring) replaced the whole console, tabs and
   * all, with "the service did not answer".
   */
  const [goalsVersion, setGoalsVersion] = React.useState(0);
  // Bumped when a model factor is saved, so the forecast and the goals both
  // recompute. The factors live on the Forecast tab, beside what they change.
  const [modelVersion, setModelVersion] = React.useState(0);
  const onFactorsChanged = () => {
    setModelVersion((v) => v + 1);
    setGoalsVersion((v) => v + 1);
  };
  const reloadSummary = React.useCallback(() => {
    fetchSummary()
      .then((next) => {
        setSummary(next);
        setStaleError(null);
      })
      .catch((error: unknown) => {
        if (error instanceof ApiError && error.needsSignIn) {
          // Not an outage. Say the true thing and offer the way back.
          setMe((current) =>
            current ? { ...current, signedIn: false } : current,
          );
          return;
        }

        setSummary((current) => {
          if (current === null) setFailed(true);
          else
            setStaleError(
              "Could not refresh. Showing the last numbers loaded.",
            );
          return current;
        });
      });
  }, []);

  // Anything logged moves both the training charts and the goals.
  const onDataChanged = () => {
    reloadSummary();
    setGoalsVersion((v) => v + 1);
  };

  React.useEffect(() => {
    setVisited((seen) => (seen.has(tab) ? seen : new Set(seen).add(tab)));
  }, [tab]);

  React.useEffect(() => {
    fetchMe()
      .then((state) => {
        setMe(state);
        if (state.signedIn) {
          reloadSummary();
        }
      })
      .catch(() => setFailed(true));
  }, [reloadSummary]);

  if (failed) {
    return (
      <Alert severity="error">
        The fitness service did not answer. Try a reload.
      </Alert>
    );
  }

  if (me === null) {
    return <CircularProgress size={28} aria-label="Loading" />;
  }

  if (!me.configured) {
    return (
      <Alert severity="info">
        Fitness tracking is not set up on this deployment yet. It needs a
        database, Google credentials and an allowed address.
      </Alert>
    );
  }

  if (!me.signedIn) {
    return (
      <SignInToSee
        message="Training data is personal. Sign in to see it."
        returnUrl="/fitness"
      />
    );
  }

  if (summary === null) {
    return <CircularProgress size={28} aria-label="Loading data" />;
  }

  return (
    <Stack spacing={3}>
      {staleError && (
        <Alert severity="warning" onClose={() => setStaleError(null)}>
          {staleError}
        </Alert>
      )}

      <Tabs
        value={tab}
        onChange={(_, next) => showTab(next)}
        aria-label="Fitness sections"
        variant="scrollable"
        allowScrollButtonsMobile
      >
        <Tab label="Goals" />
        <Tab label="Training" />
        <Tab label="Calculators" />
        <Tab label="Data" />
        <Tab label="Sources" />
      </Tabs>

      <Section index={0} tab={tab} visited={visited}>
        <GoalsPanel
          refresh={goalsVersion}
          summary={summary}
          onDataChanged={reloadSummary}
          onOpenTab={openTab}
        />
      </Section>
      <Section index={1} tab={tab} visited={visited}>
        <Stack spacing={2}>
          <Part
            title="This week and your trends"
            {...part("training", "trends")}
          >
            <Dashboard summary={summary} />
          </Part>
          <Part title="Routes on your watch" {...part("training", "routes")}>
            <RoutesCard />
          </Part>
          <Part
            title="Mileage build toward a Daniels plan"
            {...part("training", "build")}
          >
            <BuildWeekCard summary={summary} />
          </Part>
          <Part
            title="Plan research: 2-mile and 5K"
            {...part("training", "research")}
          >
            <PlanResearchCard />
          </Part>
          <Part title="Lessons learned" {...part("training", "lessons")}>
            <LessonsCard />
          </Part>
          <Part title="Next 8 weeks: AeT pace" {...part("training", "outlook")}>
            <OutlookCard outlook={summary.aerobicOutlook} />
          </Part>
          <Part
            title="How to run a threshold test"
            {...part("training", "tests")}
          >
            <TestProtocolCard />
          </Part>
          <Part title="Evoke plan" {...part("training", "evoke")}>
            <TrainingPlanPanel />
          </Part>
        </Stack>
      </Section>
      <Section index={2} tab={tab} visited={visited}>
        <Stack spacing={2}>
          <Part
            title="Run time forecast"
            {...part("calculators", "projection")}
          >
            <ProjectionPanel
              summary={summary}
              onGoalsChanged={reloadSummary}
              modelVersion={modelVersion}
              onFactorsChanged={onFactorsChanged}
            />
          </Part>
          <Part title="Pace calculator" {...part("calculators", "calculator")}>
            <PaceCalculatorCard summary={summary} />
          </Part>
          <Part
            title="Today's training paces (Daniels)"
            {...part("calculators", "paces")}
          >
            <TrainingPacesCard summary={summary} />
          </Part>
          <Part title="Pace scale" {...part("calculators", "scale")}>
            <PaceScaleCard summary={summary} />
          </Part>
          <Part title="Good times" {...part("calculators", "benchmarks")}>
            <BenchmarksCard />
          </Part>
        </Stack>
      </Section>
      <Section index={3} tab={tab} visited={visited}>
        <Stack spacing={2}>
          <Part
            title="Sync, latest activities, uploads, and logs"
            {...part("data", "intake")}
          >
            <DataPanel
              hevyApi={me.hevyApi}
              intervalsIcu={me.intervalsIcu}
              settings={summary.settings}
              onDataChanged={onDataChanged}
            />
          </Part>
          <Part title="Races and time trials" {...part("data", "efforts")}>
            <EffortsCard summary={summary} onChanged={onDataChanged} />
          </Part>
          <Part title="Where you trained" {...part("data", "places")}>
            <PlacesCard
              places={summary.places ?? []}
              onChanged={onDataChanged}
            />
          </Part>
          <Part
            title="Thresholds and treadmill incline"
            {...part("data", "thresholds")}
          >
            <Stack spacing={3}>
              <ThresholdsCard
                settings={summary.settings}
                tests={summary.fieldTests}
                suggestion={summary.thresholdSuggestion}
                onSaved={onDataChanged}
              />
              <TreadmillGradeCard
                settings={summary.settings}
                examplePace={
                  summary.aerobicTrend.length > 0
                    ? summary.aerobicTrend[summary.aerobicTrend.length - 1]
                        .medianSecPerKm
                    : null
                }
                onSaved={onDataChanged}
              />
            </Stack>
          </Part>
          <Part
            title="Rucking, calisthenics, body, and AFT readouts"
            {...part("data", "readiness")}
          >
            <ReadinessPanel readiness={summary.readiness} />
          </Part>
        </Stack>
      </Section>
      <Section index={4} tab={tab} visited={visited}>
        <SourcesPanel />
      </Section>
    </Stack>
  );
}

/** Months, and easy runs in each, before the monthly trend says anything. */
export const TREND_MONTHS = 2;
export const TREND_RUNS = 4;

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

function Dashboard({ summary }: { summary: Summary }) {
  if (summary.activityCount === 0) {
    return (
      <Alert severity="info">
        No activities yet. Upload a Garmin or Hevy export on the Data tab to
        fill in the training charts.
      </Alert>
    );
  }

  return (
    <Stack spacing={3}>
      <DigestCard />

      {summary.highlights.length > 0 && (
        <Grid container spacing={2}>
          {summary.highlights.map((highlight) => (
            <Grid
              key={highlight.kind + highlight.headline}
              size={{ xs: 12, sm: 6 }}
            >
              <Card variant="outlined" sx={{ height: "100%" }}>
                <CardContent>
                  <Chip
                    size="small"
                    label={highlight.positive ? "progress" : "attention"}
                    color={highlight.positive ? "success" : "warning"}
                    sx={{ mb: 1 }}
                  />
                  <Typography variant="subtitle1" sx={{ fontWeight: 600 }}>
                    {highlight.headline}
                  </Typography>
                  <Typography variant="body2" sx={{ color: "text.secondary" }}>
                    {highlight.evidence}
                  </Typography>
                </CardContent>
              </Card>
            </Grid>
          ))}
        </Grid>
      )}

      <Card variant="outlined">
        <CardContent>
          <Typography variant="h6">Aerobic base</Typography>
          <Typography variant="body2" sx={{ color: "text.secondary", mb: 1 }}>
            Whether your aerobic engine is growing between drift tests. Each
            month, every steady easy run&apos;s pace is scaled to your AeT heart
            rate ({summary.settings.referenceHr} bpm), and the median is
            plotted. Falling is fitness. Evoke measures improvement the same
            way: the same heart rate, more distance. It is an estimate from
            training runs, so it never sets your thresholds.
            {summary.deficiencySpread !== null && (
              <>
                {" "}
                Aerobic-to-lactate-threshold spread:{" "}
                <strong>{(summary.deficiencySpread * 100).toFixed(0)}%</strong>
                {summary.deficiencySpread > 0.1
                  ? " (over the 10% deficiency line). Base volume fixes it."
                  : " (inside the 10% line)."}
              </>
            )}
          </Typography>
          <GatedTrend points={summary.aerobicTrend} />
        </CardContent>
      </Card>

      <TrainingDoseCard
        days={summary.dailyVolume}
        weeks={summary.weeklyVolume}
        planMinutes={summary.settings.planMinutesPerWeek}
      />

      <DurabilityCard durability={summary.durability} />

      {summary.strengthTrend.length > 0 && (
        <Card variant="outlined">
          <CardContent>
            <Typography variant="h6" sx={{ mb: 1 }}>
              Strength: estimated 1RM (Epley)
            </Typography>
            <Stack spacing={0.5}>
              {latestPerExercise(summary).map((point) => (
                <Typography key={point.exercise} variant="body2">
                  {point.exercise}:{" "}
                  <strong>{Math.round(kgToLb(point.e1RmKg))} lb</strong>{" "}
                  <Typography
                    component="span"
                    variant="caption"
                    sx={{ color: "text.secondary" }}
                  >
                    (as of {point.date})
                  </Typography>
                </Typography>
              ))}
            </Stack>
          </CardContent>
        </Card>
      )}

      {summary.aerobicTrend.length > 0 && (
        <Typography variant="caption" sx={{ color: "text.secondary" }}>
          Latest month:{" "}
          {formatPace(
            summary.aerobicTrend[summary.aerobicTrend.length - 1]
              .medianSecPerKm,
          )}{" "}
          at {summary.settings.referenceHr} bpm across{" "}
          {summary.aerobicTrend[summary.aerobicTrend.length - 1].runs} runs
          {summary.aerobicTrend[summary.aerobicTrend.length - 1].indoorRuns > 0
            ? ` (${summary.aerobicTrend[summary.aerobicTrend.length - 1].indoorRuns} on a treadmill)`
            : ""}
          {(summary.aerobicTrend[summary.aerobicTrend.length - 1].gradedRuns ??
            0) > 0
            ? `, ${summary.aerobicTrend[summary.aerobicTrend.length - 1].gradedRuns} on an incline, read at their flat-equivalent pace`
            : ""}
          .
        </Typography>
      )}
    </Stack>
  );
}

function latestPerExercise(summary: Summary) {
  const byExercise = new Map<
    string,
    { exercise: string; e1RmKg: number; date: string }
  >();
  for (const point of summary.strengthTrend) {
    const existing = byExercise.get(point.exercise);
    if (!existing || existing.date < point.date) {
      byExercise.set(point.exercise, point);
    }
  }
  return [...byExercise.values()].sort((a, b) => b.e1RmKg - a.e1RmKg);
}
