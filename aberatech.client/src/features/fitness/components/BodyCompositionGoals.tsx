import Alert from "@mui/material/Alert";
import Box from "@mui/material/Box";
import Button from "@mui/material/Button";
import Collapse from "@mui/material/Collapse";
import Stack from "@mui/material/Stack";
import Table from "@mui/material/Table";
import TableBody from "@mui/material/TableBody";
import TableCell from "@mui/material/TableCell";
import TableHead from "@mui/material/TableHead";
import TableRow from "@mui/material/TableRow";
import TextField from "@mui/material/TextField";
import Typography from "@mui/material/Typography";
import * as React from "react";
import {
  type BodyComposition,
  deleteGoal,
  type GoalRow,
  type Goals,
  saveGoal,
  saveSettings,
} from "../core/api";
import { lbToKg } from "../core/format";

type Status = { ok: boolean; text: string } | null;

const BODY_FAT = "body-fat";
const BODYWEIGHT = "bodyweight-lb";

/** The id of the opening part, for the heading's button. */
export const BODY_GOALS_ID = "body-composition-goals";

/** Whether a section holds the body composition goals. */
export function holdsBodyGoals(rows: GoalRow[]): boolean {
  return rows.some((r) => r.metric === BODY_FAT || r.metric === BODYWEIGHT);
}

/** A month and year, for a table that spans years. */
export function monthYear(on: string | null): string {
  if (!on) return "over 10 years";
  return new Date(`${on}T00:00:00Z`).toLocaleDateString("en-US", {
    month: "short",
    year: "numeric",
    timeZone: "UTC",
  });
}

/** The two sentences that say how the goals are tied. */
export function tiedSentence(b: BodyComposition): string {
  const parts = [
    `From ${b.readingPercent}% at ${b.readingWeightLb} lb, you carry ${b.leanLb} lb of lean mass.`,
    `${b.targetPercent}% body fat needs about ${Math.round(b.neededLb)} lb as most lifters cut, or ${Math.round(b.neededLeanHeldLb)} lb if you keep all your lean mass.`,
  ];
  if (b.leanForGoalAtWeightGoalLb > b.leanLb) {
    parts.push(
      `${b.targetPercent}% at your ${b.weightGoalLb} lb goal needs ${Math.round(b.leanForGoalAtWeightGoalLb)} lb of lean mass, ${Math.round(b.leanForGoalAtWeightGoalLb - b.leanLb)} lb more than today.`,
    );
  }
  return parts.join(" ");
}

/** One goal, its own box and its own Save. */
function GoalField({
  label,
  unit,
  initial,
  min,
  max,
  onSave,
  reset,
}: {
  label: string;
  unit: string;
  initial: number | null;
  min: number;
  max: number;
  onSave: (value: number) => Promise<string>;
  reset?: { label: string; run: () => Promise<string> };
}) {
  const [text, setText] = React.useState(
    initial === null ? "" : String(initial),
  );
  const [status, setStatus] = React.useState<Status>(null);
  React.useEffect(() => {
    setText(initial === null ? "" : String(initial));
  }, [initial]);

  const run = async (action: () => Promise<string>) => {
    try {
      setStatus({ ok: true, text: await action() });
    } catch {
      setStatus({ ok: false, text: "Could not save. Nothing changed." });
    }
  };

  const save = () => {
    const value = Number(text);
    if (
      text.trim() === "" ||
      !Number.isFinite(value) ||
      value < min ||
      value > max
    ) {
      setStatus({ ok: false, text: `${label} must be ${min}-${max} ${unit}.` });
      return;
    }
    void run(() => onSave(value));
  };

  return (
    <Stack spacing={1}>
      <Stack direction="row" spacing={1} sx={{ alignItems: "center" }}>
        <TextField
          label={`${label} (${unit})`}
          type="number"
          size="small"
          value={text}
          onChange={(event) => setText(event.target.value)}
          slotProps={{ htmlInput: { min, max, step: unit === "%" ? 0.5 : 1 } }}
          sx={{ width: 170 }}
        />
        <Button variant="outlined" onClick={save}>
          Save
        </Button>
        {reset ? (
          <Button onClick={() => void run(reset.run)}>{reset.label}</Button>
        ) : null}
      </Stack>
      {status ? (
        <Alert severity={status.ok ? "success" : "error"}>{status.text}</Alert>
      ) : null}
    </Stack>
  );
}

/**
 * The body composition goals, set here, and the weights between now and the
 * body fat goal. Neb, 2026-12-17: the goal weight could only be saved with
 * the record book and birth year, the body fat goal could not be changed,
 * and the tie between the two was not plain.
 */
export default function BodyCompositionGoals({
  goals,
  rows,
  onSaved,
  open,
}: {
  goals: Goals;
  rows: GoalRow[];
  onSaved: () => void;
  /** Opened from the section's heading row, so closed it adds no height. */
  open: boolean;
}) {
  const fat = rows.find((r) => r.metric === BODY_FAT);
  const weight = rows.find((r) => r.metric === BODYWEIGHT);
  const b = goals.bodyComposition;
  const fatSetHere = fat?.goalBasisLabel === "set on this page";

  const saveWeight = async (lb: number) => {
    await saveSettings({ goalWeightKg: lbToKg(lb) });
    onSaved();
    return `Saved the goal weight, ${lb} lb. The weight plan stops there too. Nothing else changed.`;
  };

  const saveFat = async (percent: number) => {
    await saveGoal({
      metric: BODY_FAT,
      targetValue: percent,
      targetDate: goals.dueOn ?? new Date().toISOString().slice(0, 10),
      label: "Body fat %",
    });
    onSaved();
    return `Saved the body fat goal, ${percent}%. Nothing else changed.`;
  };

  const resetToSheet = async () => {
    await deleteGoal(BODY_FAT);
    onSaved();
    return "The body fat goal is your sheet's again.";
  };

  return (
    <Box>
      <Collapse in={open} id={BODY_GOALS_ID}>
        <Stack spacing={2} sx={{ mt: 1 }}>
          <Stack direction={{ xs: "column", sm: "row" }} spacing={2}>
            <GoalField
              label="Goal weight"
              unit="lb"
              initial={weight?.goal ?? null}
              min={66}
              max={550}
              onSave={saveWeight}
            />
            <GoalField
              label="Goal body fat"
              unit="%"
              initial={fat?.goal ?? null}
              min={3}
              max={50}
              onSave={saveFat}
              reset={
                fatSetHere
                  ? { label: "Use the sheet's", run: resetToSheet }
                  : undefined
              }
            />
          </Stack>

          {b ? (
            <Box component="section" aria-label="Weight and body fat together">
              <Typography variant="subtitle1" component="h3">
                Weight and body fat together
              </Typography>
              <Typography variant="body2" sx={{ mb: 1 }}>
                {tiedSentence(b)}
              </Typography>
              <Box sx={{ overflowX: "auto" }}>
                <Table
                  size="small"
                  sx={{ "& td, & th": { py: 0.5, px: { xs: 0.5, sm: 1.5 } } }}
                >
                  <TableHead>
                    <TableRow>
                      <TableCell sx={{ pl: 0 }}>Weight (lb)</TableCell>
                      <TableCell align="right">Body fat, lifting (%)</TableCell>
                      <TableCell align="right">
                        Body fat, all lean kept (%)
                      </TableCell>
                      <TableCell align="right">
                        At {b.rateLbPerWeek} lb a week
                      </TableCell>
                      <TableCell align="right" sx={{ pr: 0 }}>
                        At {b.planRateLbPerWeek} lb a week
                      </TableCell>
                    </TableRow>
                  </TableHead>
                  <TableBody>
                    {b.rows.map((r) => (
                      <TableRow key={`${r.weightLb}-${r.label ?? ""}`}>
                        <TableCell sx={{ pl: 0 }}>
                          {r.weightLb}
                          {r.label ? (
                            <Typography
                              component="span"
                              variant="caption"
                              color="text.secondary"
                            >
                              {" "}
                              {r.label}
                            </Typography>
                          ) : null}
                        </TableCell>
                        <TableCell align="right">{r.bodyFat}</TableCell>
                        <TableCell align="right">{r.bodyFatLeanHeld}</TableCell>
                        <TableCell align="right">{monthYear(r.on)}</TableCell>
                        <TableCell align="right" sx={{ pr: 0 }}>
                          {monthYear(r.onPlanRate)}
                        </TableCell>
                      </TableRow>
                    ))}
                  </TableBody>
                </Table>
              </Box>
              <Typography
                variant="caption"
                color="text.secondary"
                component="p"
                sx={{ mt: 1 }}
              >
                Body fat, lifting: 83% of each pound lost is fat when you lift
                through a cut (Heymsfield 2014). All lean kept: today's lean
                mass over the weight. {b.rateLbPerWeek} lb a week is your rate
                from here on the Bodyweight row, from your weigh-ins and your
                plan. {b.planRateLbPerWeek} lb a week is your plan's{" "}
                {b.planLbPerWeek} lb at the share dieters reach (Thomas 2013).
                Each pound of lean mass you gain raises the weight for{" "}
                {b.targetPercent}% by{" "}
                {(1 / (1 - b.targetPercent / 100)).toFixed(2)} lb.
              </Typography>
            </Box>
          ) : null}
        </Stack>
      </Collapse>
    </Box>
  );
}
