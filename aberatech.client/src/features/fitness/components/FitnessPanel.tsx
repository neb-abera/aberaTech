import Alert from "@mui/material/Alert";
import Box from "@mui/material/Box";
import CircularProgress from "@mui/material/CircularProgress";
import Stack from "@mui/material/Stack";
import Tab from "@mui/material/Tab";
import Tabs from "@mui/material/Tabs";
import * as React from "react";
import { useLocation, useNavigate, useSearchParams } from "react-router";
import { useNewestRead } from "../../../hooks/useNewestRead";
import PaceScaleCard from "../../pace/components/PaceScaleCard";
import SignInToSee from "../../progress/components/SignInToSee";
import {
  ApiError,
  type FitnessMe,
  fetchGoals,
  fetchMe,
  fetchSummary,
  type Summary,
} from "../core/api";
import { fetchRunPlan, type RunPlan } from "../core/runPlan";
import BenchmarksCard from "./BenchmarksCard";
import DanielsPlan from "./DanielsPlan";
import DataPanel from "./DataPanel";
import EffortsCard from "./EffortsCard";
import GoalsPanel from "./GoalsPanel";
import LessonsCard from "./LessonsCard";
import PaceCalculatorCard, {
  type GoalRace,
  goalRaces,
} from "./PaceCalculatorCard";
import Part from "./Part";
import PlacesCard from "./PlacesCard";
import PlanResearchCard from "./PlanResearchCard";
import ProjectionPanel from "./ProjectionPanel";
import RacePacesCard from "./RacePacesCard";
import ReadinessPanel from "./ReadinessPanel";
import RoutesCard from "./RoutesCard";
import SourcesPanel from "./SourcesPanel";
import TestProtocolCard from "./TestProtocolCard";
import ThresholdsCard from "./ThresholdsCard";
import TrainingPacesCard from "./TrainingPacesCard";
import TreadmillGradeCard, {
  DEFAULT_GRADE_PERCENT,
} from "./TreadmillGradeCard";
import WeekAndTrends from "./WeekAndTrends";

/** The tabs, in order. The slug is what goes in the URL. */
export const TAB_SLUGS: readonly string[] = [
  "goals",
  "training",
  "calculators",
  "data",
  "sources",
];

/**
 * Each tab's collapsible sections, in order. A link lands on a section by
 * naming its slug in the address as `open`.
 */
const PARTS: Readonly<Record<string, readonly string[]>> = {
  // The Daniels plan comes first, in the same section box as the rest
  // (Neb, 2026-12-30). His trends come next, then the routes on his watch
  // (Neb, 2026-12-22).
  training: ["daniels", "trends", "routes", "research", "lessons", "tests"],
  calculators: [
    "projection",
    "calculator",
    "paces",
    "race-paces",
    "scale",
    "benchmarks",
  ],
  data: ["intake", "efforts", "places", "thresholds", "readiness"],
};

/**
 * The one section that loads open among others: the Daniels plan, so today's
 * run shows with no taps (Neb, 2026-12-29).
 */
const OPEN_AT_LOAD = "training/daniels";

/**
 * Which sections are open when the page loads: the Daniels plan, and the
 * only one on a tab. Nothing is remembered between loads (Neb, 2026-12-29).
 */
function initialParts(): Record<string, boolean> {
  const open: Record<string, boolean> = {};
  for (const [tab, parts] of Object.entries(PARTS)) {
    for (const part of parts) {
      const key = `${tab}/${part}`;
      open[key] = parts.length === 1 || key === OPEN_AT_LOAD;
    }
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
  const { hash } = useLocation();
  const navigate = useNavigate();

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

  // A link's `open` is spent once: it opens the section, then leaves the
  // address, so a refresh or a remembered address starts closed. The hash
  // stays, because Part scrolls to the section it names.
  React.useEffect(() => {
    if (!linked) return;
    const key = `${slug}/${linked}`;
    setOpenParts((current) =>
      key in current ? { ...current, [key]: true } : current,
    );
    const rest = new URLSearchParams(params);
    rest.delete("open");
    navigate({ search: rest.toString(), hash }, { replace: true });
  }, [slug, linked, params, hash, navigate]);

  /** Open or close one section, for this visit only. */
  const togglePart = (key: string, open: boolean) => {
    setOpenParts((current) => ({ ...current, [key]: open }));
    // A link's hash would scroll the page when its section opens again.
    if (hash) setParams(params, { replace: true });
  };

  /** Props for one section of the open tab's layout. */
  const part = (tabSlug: string, id: string) => {
    const key = `${tabSlug}/${id}`;
    return {
      id: `${tabSlug}-${id}`,
      open: openParts[key] ?? false,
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
  const [plan, setPlan] = React.useState<RunPlan>({ status: "loading" });
  const beginPlan = useNewestRead();
  const loadPlan = React.useCallback(() => {
    const newest = beginPlan();
    setPlan({ status: "loading" });
    fetchRunPlan().then((next) => {
      if (newest()) setPlan(next);
    });
  }, [beginPlan]);
  const beginSummary = useNewestRead();
  const reloadSummary = React.useCallback(() => {
    const newest = beginSummary();
    fetchSummary()
      .then((next) => {
        if (!newest()) return;
        setSummary(next);
        setStaleError(null);
      })
      .catch((error: unknown) => {
        if (!newest()) return;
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
  }, [beginSummary]);

  // The week's speeds and the pace table's each come from the VDOT and the
  // incline on file, and each answer names the pair it was made from. When
  // the two differ, one answer is older than a save or a sync. Both are read
  // again, once for each pair, so one page never prints two VDOTs.
  const askedFor = React.useRef<string | null>(null);
  React.useEffect(() => {
    if (!summary || plan.status !== "ready" || plan.vdot == null) return;
    const { startVdot, treadmillGradePercent } = summary.settings;
    const table = `${startVdot} ${treadmillGradePercent ?? DEFAULT_GRADE_PERCENT}`;
    const week = `${plan.vdot} ${plan.gradePercent}`;
    if (table === week) {
      askedFor.current = null;
      return;
    }
    const pair = `${table} ${week}`;
    if (askedFor.current === pair) return;
    askedFor.current = pair;
    fetchRunPlan().then(setPlan);
    reloadSummary();
  }, [summary, plan, reloadSummary]);

  // Anything logged moves both the training charts and the goals.
  const onDataChanged = () => {
    reloadSummary();
    setGoalsVersion((v) => v + 1);
  };

  // A page left open reads again when it is shown again. On 2027-01-01 a
  // Training page in a second tab kept the old VDOT after a race was entered
  // in the first. The plan on screen stays until the new one arrives.
  const signedIn = me?.signedIn === true;
  React.useEffect(() => {
    if (!signedIn) return;
    const onShow = () => {
      if (document.visibilityState !== "visible") return;
      reloadSummary();
      setGoalsVersion((v) => v + 1);
      fetchRunPlan().then((next) =>
        setPlan((had) =>
          next.status === "failed" && had.status === "ready" ? had : next,
        ),
      );
    };
    document.addEventListener("visibilitychange", onShow);
    return () => document.removeEventListener("visibilitychange", onShow);
  }, [signedIn, reloadSummary]);

  React.useEffect(() => {
    setVisited((seen) => (seen.has(tab) ? seen : new Set(seen).add(tab)));
  }, [tab]);

  React.useEffect(() => {
    fetchMe()
      .then((state) => {
        setMe(state);
        if (state.signedIn) {
          reloadSummary();
          loadPlan();
        }
      })
      .catch(() => setFailed(true));
  }, [reloadSummary, loadPlan]);

  // Read when the tab opens, ahead of the calculator's own section, which
  // waits for them. A failed read leaves the goals it had.
  const [races, setRaces] = React.useState<GoalRace[] | null>(null);
  const calculating =
    me?.signedIn === true && visited.has(TAB_SLUGS.indexOf("calculators"));
  // biome-ignore lint/correctness/useExhaustiveDependencies: goalsVersion asks again
  React.useEffect(() => {
    if (!calculating) return;
    const controller = new AbortController();
    fetchGoals(controller.signal)
      .then((read) =>
        setRaces(goalRaces(read.sections.flatMap((section) => section.rows))),
      )
      .catch(() => {
        if (!controller.signal.aborted) setRaces((had) => had ?? []);
      });
    return () => controller.abort();
  }, [calculating, goalsVersion]);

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
          plan={plan}
          onDataChanged={reloadSummary}
          onOpenTab={openTab}
        />
      </Section>
      <Section index={1} tab={tab} visited={visited}>
        <Stack spacing={2}>
          <Part title="Daniels plan" {...part("training", "daniels")}>
            <DanielsPlan plan={plan} summary={summary} onRetry={loadPlan} />
          </Part>
          <Part
            title="This week and your trends"
            {...part("training", "trends")}
          >
            <WeekAndTrends summary={summary} plan={plan} />
          </Part>
          <Part title="Routes on your watch" {...part("training", "routes")}>
            <RoutesCard />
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
          <Part
            title="How to run a threshold test"
            {...part("training", "tests")}
          >
            <TestProtocolCard />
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
              runPlan={plan}
              onGoalsChanged={reloadSummary}
              modelVersion={modelVersion}
              onFactorsChanged={onFactorsChanged}
            />
          </Part>
          <Part title="Pace calculator" {...part("calculators", "calculator")}>
            <PaceCalculatorCard summary={summary} goals={races} />
          </Part>
          <Part
            title="Today's training paces (Daniels)"
            {...part("calculators", "paces")}
          >
            <TrainingPacesCard summary={summary} />
          </Part>
          <Part title="Race paces" {...part("calculators", "race-paces")}>
            <RacePacesCard summary={summary} />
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
