import Alert from "@mui/material/Alert";
import Box from "@mui/material/Box";
import Button from "@mui/material/Button";
import ButtonBase from "@mui/material/ButtonBase";
import Stack from "@mui/material/Stack";
import TextField from "@mui/material/TextField";
import * as React from "react";
import Typography from "../../../components/Words";
import {
  type GoalRow,
  type GoalSection,
  type Goals,
  oneDriveConnectUrl,
  type Summary,
  saveWorkbookGoal,
  WorkbookSaveError,
} from "../core/api";
import {
  formatSeconds,
  goalName,
  kgToLb,
  kmPaceToMile,
  lbToKg,
  milePaceToKm,
  parseClock,
} from "../core/format";
import AftEntry from "./AftEntry";
import WeightFatTable, { BODY_FAT, BODYWEIGHT } from "./BodyCompositionGoals";
import BodyCompositionResearchCard from "./BodyCompositionResearchCard";
import { WeighIn } from "./DataPanel";
import DxaScansCard from "./DxaScansCard";
import EffortsCard from "./EffortsCard";
import FbiEntry from "./FbiEntry";
import PlacesCard from "./PlacesCard";
import TestProtocolCard from "./TestProtocolCard";
import ThresholdsCard from "./ThresholdsCard";
import TreadmillGradeCard from "./TreadmillGradeCard";
import UnitField from "./UnitField";
import WeightPlanCard from "./WeightPlanCard";

/** Opens another tab of the console, at one of its sections. */
export type OpenTab = (tab: string, part?: string) => void;

/** The goals a row can hold, in the row's own unit, as the server bounds them. */
export const GOAL_BOUNDS: Readonly<Record<string, [number, number]>> = {
  s: [1, 86399],
  "s/mi": [180, 1800],
  reps: [1, 500],
  lb: [1, 1500],
  "%": [3, 50],
  m: [1, 10000],
};

const isTime = (unit: string) => unit === "s" || unit === "s/mi";

/**
 * The rows the workbook holds in pounds or minutes a mile. The page shows and
 * takes them in metric, and saves them in the row's own unit.
 */
const CONVERTED: Readonly<
  Record<
    string,
    {
      quantity: "mass" | "pace";
      suffix: string;
      toMetric: (value: number) => number;
      /** Rounded past what a screen shows, so 81.65 kg saves as 180 lb. */
      toRow: (value: number) => number;
    }
  >
> = {
  lb: {
    quantity: "mass",
    suffix: " kg",
    toMetric: lbToKg,
    toRow: (kg) => Number(kgToLb(kg).toFixed(2)),
  },
  "s/mi": {
    quantity: "pace",
    suffix: "/km",
    toMetric: milePaceToKm,
    toRow: (secPerKm) => Number(kmPaceToMile(secPerKm).toFixed(1)),
  },
};

/** The goal as it is typed: m:ss for a time, the bare number otherwise. */
export function goalText(unit: string, value: number | null): string {
  if (value === null) return "";
  const converted = CONVERTED[unit];
  if (converted) {
    const metric = converted.toMetric(value);
    return converted.quantity === "pace"
      ? formatSeconds(metric)
      : String(Number(metric.toFixed(1)));
  }
  if (!isTime(unit)) return String(Number(value.toFixed(1)));
  // A sprint is timed to the tenth.
  if (!Number.isInteger(value) && value < 600) {
    const minutes = Math.floor(value / 60);
    return `${minutes}:${(value - minutes * 60).toFixed(1).padStart(4, "0")}`;
  }
  return formatSeconds(value);
}

/** The typed goal in the row's unit, or why it cannot be one. */
export function parseGoal(
  unit: string,
  text: string,
): { value: number } | { error: string } {
  const value = isTime(unit) ? parseClock(text) : Number(text.trim());
  const [min, max] = GOAL_BOUNDS[unit] ?? [0, 0];
  if (text.trim() === "" || value === null || !Number.isFinite(value)) {
    return {
      error: isTime(unit)
        ? "Enter a time, such as 9:30 or 1:10:54."
        : "Enter a number.",
    };
  }
  if (value < min || value > max) {
    return {
      error: isTime(unit)
        ? `Enter a time from ${formatSeconds(min)} to ${formatSeconds(max)}.`
        : `Enter ${min} to ${max} ${unit}.`,
    };
  }
  return { value };
}

/** A goal typed in metric units as the row's own, or why it cannot be one. */
export function goalFromMetric(
  unit: string,
  metric: number | null,
): { value: number } | { error: string } {
  const converted = CONVERTED[unit];
  const pace = converted?.quantity === "pace";
  if (!converted || metric === null || !Number.isFinite(metric)) {
    return {
      error: pace ? "Enter a pace, such as 4:58." : "Enter a number.",
    };
  }
  const value = converted.toRow(metric);
  const [min, max] = GOAL_BOUNDS[unit];
  if (value < min || value > max) {
    const [low, high] = [min, max].map((bound) => goalText(unit, bound));
    return { error: `Enter ${low} to ${high}${converted.suffix}.` };
  }
  return { value };
}

const RUNS = new Set([
  "run-3200m",
  "run-2mi",
  "run-5mi",
  "run-10mi",
  "run-1.5mi",
  "sprint-300m",
]);
const LIFTS = new Set([
  "bench-1rm-lb",
  "front-squat-1rm-lb",
  "back-squat-1rm-lb",
  "farmer-carry-1.5bw-m",
]);

/** One input that feeds a goal: its button label and what it opens. */
interface Input {
  key: string;
  label: string;
  render: () => React.ReactNode;
}

/** The inputs that feed a row's forecast, in the order they matter. */
function inputsFor(
  row: GoalRow,
  test: GoalSection["test"],
  goals: Goals,
  summary: Summary,
  onChanged: () => void,
): Input[] {
  const metric = row.metric ?? "";
  const inputs: Input[] = [];
  const efforts: Input = {
    key: "efforts",
    label: "Races and time trials",
    render: () => <EffortsCard summary={summary} onChanged={onChanged} />,
  };
  const places: Input = {
    key: "places",
    label: "Where you trained",
    render: () => (
      <PlacesCard places={summary.places ?? []} onChanged={onChanged} />
    ),
  };

  if (test === "aft") {
    inputs.push({
      key: "aft",
      label: "Log an AFT",
      render: () => <AftEntry onSaved={onChanged} />,
    });
  }
  if (test === "fbi") {
    inputs.push({
      key: "fbi",
      label: "Log an FBI test",
      render: () => <FbiEntry onSaved={onChanged} />,
    });
  }
  if (RUNS.has(metric)) inputs.push(efforts, places);
  if (metric === "aet-pace") {
    inputs.push(
      {
        key: "thresholds",
        label: "Thresholds",
        render: () => (
          <ThresholdsCard
            settings={summary.settings}
            tests={summary.fieldTests}
            suggestion={summary.thresholdSuggestion}
            onSaved={onChanged}
          />
        ),
      },
      {
        key: "protocol",
        label: "How to run a threshold test",
        render: () => <TestProtocolCard />,
      },
      {
        key: "incline",
        label: "Treadmill incline",
        render: () => (
          <TreadmillGradeCard
            settings={summary.settings}
            examplePace={
              summary.aerobicTrend[summary.aerobicTrend.length - 1]
                ?.medianSecPerKm ?? null
            }
            onSaved={onChanged}
          />
        ),
      },
      places,
    );
  }
  if (metric === BODYWEIGHT) {
    inputs.push(
      {
        key: "plan",
        label: "Weight plan",
        render: () => (
          <WeightPlanCard settings={summary.settings} onSaved={onChanged} />
        ),
      },
      {
        key: "weigh-in",
        label: "Weigh-ins",
        render: () => <WeighIn onSaved={onChanged} />,
      },
    );
  }
  if (metric === BODY_FAT) {
    inputs.push({
      key: "dxa",
      label: "DXA scans",
      render: () => <DxaScansCard onSaved={onChanged} />,
    });
  }
  if (metric === BODYWEIGHT || metric === BODY_FAT) {
    const b = goals.bodyComposition;
    if (b) {
      inputs.push({
        key: "together",
        label: "Weight and body fat together",
        render: () => <WeightFatTable b={b} />,
      });
    }
    inputs.push({
      key: "athletes",
      label: "You against male athletes",
      render: () => (
        <BodyCompositionResearchCard
          body={summary.readiness?.body}
          kgPerWeek={summary.settings.weightPlanKgPerWeek}
          heightCm={summary.settings.heightCm}
          goalWeightKg={summary.settings.goalWeightKg}
          budget={summary.budget}
        />
      ),
    });
  }
  return inputs;
}

/** The tools that work with a row's number, on the Calculators tab. */
function toolsFor(row: GoalRow): Array<{ label: string; part: string }> {
  const metric = row.metric ?? "";
  if (RUNS.has(metric)) {
    return [
      { label: "Run time forecast", part: "projection" },
      { label: "Pace calculator", part: "calculator" },
      { label: "Training paces", part: "paces" },
    ];
  }
  if (metric === "aet-pace") {
    return [{ label: "Training paces", part: "paces" }];
  }
  return [];
}

/** A link to another tab of the console, at one of its sections. */
interface TabLink {
  label: string;
  tab: string;
  part: string;
}

const TAB_NAMES: Readonly<Record<string, string>> = {
  calculators: "Calculators",
  training: "Training",
};

/** Every link a row's goal page carries to another tab. */
function linksFor(row: GoalRow): TabLink[] {
  const links: TabLink[] = toolsFor(row).map((t) => ({
    ...t,
    tab: "calculators",
  }));
  if (LIFTS.has(row.metric ?? "")) {
    links.push({ label: "Your Hevy lifts", tab: "training", part: "trends" });
  }
  return links;
}

/** "On the Calculators tab", or "On other tabs" when the links go to more than one. */
function linksHeading(links: TabLink[]): string {
  const tabs = [...new Set(links.map((l) => l.tab))];
  return tabs.length === 1
    ? `On the ${TAB_NAMES[tabs[0]] ?? tabs[0]} tab`
    : "On other tabs";
}

interface InputItem {
  key: string;
  label: string;
  onClick: () => void;
  /** Set for a log that opens here: whether its form is open. */
  open?: boolean;
  /** The open form, drawn right under its row. */
  panel?: React.ReactNode;
  /** Set for a link: the tab it goes to. */
  tab?: string;
}

/**
 * One group of the inputs as a bordered list of full-width rows, each 44 px
 * tall, its action named on the right. A list never wraps a control onto a
 * line of its own. Neb, 2026-12-20, of the chips and arrow links that shared
 * one row: "that is disorganized and ugly". He picked this list.
 */
function InputList({
  heading,
  items,
}: {
  heading: string;
  items: InputItem[];
}) {
  const id = React.useId();
  if (items.length === 0) return null;
  return (
    <Box sx={{ "& + &": { mt: 1.5 } }}>
      <Typography
        id={id}
        variant="caption"
        component="h4"
        color="text.secondary"
        sx={{ display: "block", mb: 0.5 }}
      >
        {heading}
      </Typography>
      <Box
        component="ul"
        aria-labelledby={id}
        sx={{
          listStyle: "none",
          m: 0,
          p: 0,
          border: 1,
          borderColor: "divider",
          borderRadius: 1,
          overflow: "hidden",
        }}
      >
        {items.map((item) => (
          <Box
            component="li"
            key={item.key}
            sx={{ "& + &": { borderTop: 1, borderColor: "divider" } }}
          >
            <ButtonBase
              onClick={item.onClick}
              aria-expanded={item.tab ? undefined : item.open}
              sx={{
                width: "100%",
                minHeight: 44,
                px: 1.5,
                py: 1,
                display: "flex",
                flexWrap: "wrap",
                justifyContent: "space-between",
                alignItems: "center",
                columnGap: 1.5,
                textAlign: "left",
                typography: "body2",
                color: "text.primary",
                "&:hover": { bgcolor: "action.hover" },
              }}
            >
              <span>{goalName(item.label)}</span>
              <Typography
                component="span"
                variant="caption"
                aria-hidden
                sx={{
                  color: item.tab ? "accentText.primary" : "text.secondary",
                  whiteSpace: "nowrap",
                }}
              >
                {item.tab ? `${item.tab} →` : item.open ? "Close ▴" : "Open ▾"}
              </Typography>
            </ButtonBase>
            {item.panel ? (
              <Box
                component="section"
                aria-label={goalName(item.label)}
                sx={{
                  p: { xs: 1, sm: 1.5 },
                  borderTop: 1,
                  borderColor: "divider",
                }}
              >
                {item.panel}
              </Box>
            ) : null}
          </Box>
        ))}
      </Box>
    </Box>
  );
}

function Block({
  title,
  children,
}: {
  title: string;
  children: React.ReactNode;
}) {
  return (
    <Box
      component="section"
      aria-label={title}
      sx={{
        border: 1,
        borderColor: "divider",
        borderRadius: 1,
        p: 1.5,
        minWidth: 0,
      }}
    >
      <Typography variant="subtitle2" component="h3" sx={{ mb: 0.5 }}>
        {title}
      </Typography>
      {children}
    </Box>
  );
}

/**
 * The workbook named so it reads the same on any device: the OneDrive
 * folders and file name, and its sheet. Neb, 2026-12-17: "the local
 * workbook" does not make sense on various devices.
 */
export function workbookPlace(goals: Goals): string {
  const sheet = goals.source.sheetName
    ? `, sheet ${goals.source.sheetName}`
    : "";
  const path = goals.source.path ?? "";
  if (goals.source.origin === "OneDrive") {
    const folders = path
      ? path.split("/").filter(Boolean).join(" › ")
      : "physical fitness goals.xlsx";
    return `OneDrive › ${folders}${sheet}`;
  }
  const name = path.split(/[\\/]/).pop() || "physical fitness goals.xlsx";
  return `${name}${sheet}, a copy on the server that runs this page (not your OneDrive file)`;
}

type Saving = { ok: boolean; text: string; needsGrant?: boolean } | null;

/**
 * The goal itself, changed here and saved into the workbook. A goal the
 * sheet works out, or one another goal sets, says where to change it.
 */
function GoalEditor({
  row,
  goals,
  onGoalSaved,
}: {
  row: GoalRow;
  goals: Goals;
  onGoalSaved: (row: number, value: number | null) => void;
}) {
  const [text, setText] = React.useState(goalText(row.unit, row.goal));
  const [status, setStatus] = React.useState<Saving>(null);
  const converted = CONVERTED[row.unit];
  const metricGoal =
    converted && row.goal !== null ? converted.toMetric(row.goal) : null;
  const [metric, setMetric] = React.useState(metricGoal);
  React.useEffect(() => {
    setText(goalText(row.unit, row.goal));
    setMetric(metricGoal);
  }, [row.unit, row.goal, metricGoal]);

  const pinned = row.goalBasisLabel?.startsWith("pinned") ?? false;
  const setHere = row.goalBasisLabel === "set on this page";
  const fromOneDrive = goals.source.origin === "OneDrive";
  const cell = `${row.goalColumn}${row.row}`;
  const where = workbookPlace(goals);

  if (pinned) {
    return (
      <Typography variant="body2" color="text.secondary">
        Set from your 3200 m goal. {row.goalBasis} Change the 3200 m goal to
        move it.
      </Typography>
    );
  }
  if (row.goalFormula && !row.goalEditable) {
    return (
      <Typography variant="body2" color="text.secondary">
        Cell {row.goalColumn}
        {row.row} of {workbookPlace(goals)} works this goal out with =
        {row.goalFormula}. Change it there.
      </Typography>
    );
  }
  if (!row.goalEditable) {
    return (
      <Typography variant="body2" color="text.secondary">
        Change this goal in cell {row.goalColumn}
        {row.row} of {workbookPlace(goals)}.
      </Typography>
    );
  }
  // A file on the server that cannot be written, such as the read-only
  // fixture under make up, is read here and changed only in the sheet.
  if (!fromOneDrive && goals.source.canWrite === false) {
    return (
      <Typography variant="body2" color="text.secondary">
        This copy is read-only. Change this goal in cell {cell} of {where}.
      </Typography>
    );
  }

  const save = async () => {
    const parsed = converted
      ? goalFromMetric(row.unit, metric)
      : parseGoal(row.unit, text);
    if ("error" in parsed) {
      setStatus({ ok: false, text: parsed.error });
      return;
    }
    const before = row.goal;
    // The page shows the new goal at once. The save to the workbook follows.
    onGoalSaved(row.row, parsed.value);
    setStatus({ ok: true, text: `Saving to cell ${cell} of ${where}…` });
    try {
      await saveWorkbookGoal(row.row, parsed.value);
      setStatus({ ok: true, text: `Saved to cell ${cell} of ${where}.` });
      onGoalSaved(row.row, null);
    } catch (error) {
      onGoalSaved(row.row, before);
      setStatus({
        ok: false,
        text:
          error instanceof WorkbookSaveError
            ? `Not saved. ${error.message}`
            : "Not saved. The server did not answer.",
        needsGrant: error instanceof WorkbookSaveError && error.needsGrant,
      });
    }
  };

  const grantNeeded =
    status?.needsGrant || (fromOneDrive && goals.source.canWrite === false);

  return (
    <Stack spacing={1}>
      <Stack
        direction="row"
        spacing={1}
        useFlexGap
        sx={{ alignItems: "center", flexWrap: "wrap", rowGap: 1 }}
      >
        {converted ? (
          <UnitField
            label="Goal"
            quantity={converted.quantity}
            size="small"
            value={metric}
            onChange={(value) => {
              setMetric(value);
              setStatus(null);
            }}
            onKeyDown={(event) => {
              if (event.key === "Enter") void save();
            }}
            slotProps={{
              htmlInput: { "aria-label": `${goalName(row.label)} goal` },
            }}
            sx={{ width: 170 }}
          />
        ) : (
          <TextField
            label={`Goal (${isTime(row.unit) ? "time" : row.unit})`}
            size="small"
            value={text}
            onChange={(event) => {
              setText(event.target.value);
              setStatus(null);
            }}
            onKeyDown={(event) => {
              if (event.key === "Enter") void save();
            }}
            slotProps={{
              htmlInput: {
                inputMode: isTime(row.unit) ? "text" : "decimal",
                "aria-label": `${goalName(row.label)} goal`,
              },
            }}
            sx={{ width: 170 }}
          />
        )}
        <Button
          variant="outlined"
          onClick={() => void save()}
          aria-label={`Save the ${goalName(row.label)} goal`}
        >
          Save
        </Button>
      </Stack>
      <Typography variant="caption" color="text.secondary">
        Saves to cell {cell}
        {row.goalColumn === "D" ? " (Ideal column)" : " (2027 column)"} of{" "}
        {where}. The page keeps no copy.
        {setHere && row.sheetGoal != null
          ? ` Set on this page before goals were saved to the sheet. The sheet says ${goalText(row.unit, row.sheetGoal)}${converted?.suffix ?? (row.unit === "%" ? "%" : "")}. Saving puts this goal in the sheet.`
          : ""}
      </Typography>
      {status ? (
        <Alert
          severity={status.ok ? "success" : "error"}
          role="status"
          sx={{ py: 0 }}
        >
          {status.text}
        </Alert>
      ) : null}
      {grantNeeded ? (
        <Alert
          severity="info"
          action={
            <Button color="inherit" size="small" href={oneDriveConnectUrl}>
              Connect OneDrive
            </Button>
          }
        >
          OneDrive was connected to read only. Connect it again to save goals
          from this page.
        </Alert>
      ) : null}
    </Stack>
  );
}

/**
 * One goal on one page: the goal, changed here and saved into the workbook;
 * where you are; the forecast with its arithmetic; and the inputs that feed
 * it. Neb, 2026-12-17: tie the goals, current performance, and the inputs
 * that change them together.
 */
export default function GoalPage({
  row,
  test,
  goals,
  summary,
  onChanged,
  onGoalSaved,
  onOpenTab,
  standing,
  forecastParts,
  filedParts,
}: {
  row: GoalRow;
  test: GoalSection["test"];
  goals: Goals;
  summary: Summary | null;
  /** Data that feeds the forecasts changed: read the goals and the log again. */
  onChanged: () => void;
  /** A goal saved, shown at once; null once the workbook has it. */
  onGoalSaved: (row: number, value: number | null) => void;
  onOpenTab?: OpenTab;
  /** The latest result, its date and source, and the sheet's baseline. */
  standing: React.ReactNode;
  /** The forecast's own lines, from the Goals tab. */
  forecastParts: React.ReactNode;
  /** What the newest filing said for this goal, read only. */
  filedParts?: React.ReactNode;
}) {
  const inputs = summary ? inputsFor(row, test, goals, summary, onChanged) : [];
  const links = onOpenTab ? linksFor(row) : [];
  const [shown, setShown] = React.useState<string | null>(null);

  return (
    // The page opens in a table cell, which would widen to fit the widest
    // log a row opens. Contained, the page takes the cell's width and a wide
    // log scrolls inside its own card.
    <Stack spacing={1.5} sx={{ py: 1.5, containerType: "inline-size" }}>
      <Box
        sx={{
          display: "grid",
          gap: 1.5,
          gridTemplateColumns: {
            xs: "minmax(0, 1fr)",
            // The goal page opens inside a half-width card on a desktop, so
            // the two blocks sit side by side only on a wide screen.
            xl: "minmax(0, 1fr) minmax(0, 1fr)",
          },
          alignItems: "start",
        }}
      >
        <Block title="Goal">
          <GoalEditor row={row} goals={goals} onGoalSaved={onGoalSaved} />
        </Block>
        <Block title="Where you are">{standing}</Block>
      </Box>

      <Block title="Forecast">
        {row.forecast ? (
          forecastParts
        ) : (
          <Typography variant="body2" color="text.secondary">
            No model forecasts this row.
          </Typography>
        )}
      </Block>

      {row.forecast && filedParts ? (
        <Block title="Filed prediction">{filedParts}</Block>
      ) : null}

      {inputs.length > 0 || links.length > 0 ? (
        <Block title="Inputs that feed it">
          <InputList
            heading="Log here"
            items={inputs.map((i) => ({
              key: i.key,
              label: i.label,
              open: shown === i.key,
              onClick: () => setShown(shown === i.key ? null : i.key),
              panel: shown === i.key ? i.render() : null,
            }))}
          />
          <InputList
            heading={linksHeading(links)}
            items={links.map((l) => ({
              key: `${l.tab}-${l.part}`,
              label: l.label,
              tab: TAB_NAMES[l.tab] ?? l.tab,
              onClick: () => onOpenTab?.(l.tab, l.part),
            }))}
          />
        </Block>
      ) : null}
    </Stack>
  );
}
