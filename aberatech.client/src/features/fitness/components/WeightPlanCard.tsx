import Alert from "@mui/material/Alert";
import Button from "@mui/material/Button";
import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
import Stack from "@mui/material/Stack";
import TextField from "@mui/material/TextField";
import * as React from "react";
import Typography from "../../../components/Words";
import { type SettingsDto, saveSettings } from "../core/api";
import { formatKg } from "../core/format";
import { useInPart } from "./Part";
import UnitField from "./UnitField";

/** The fastest plan the server accepts, in kilograms a week. */
const MAX_KG_PER_WEEK = 1.5;

/**
 * The weight change you are making on purpose: the day it began and its
 * kilograms a week. The Bodyweight and Body fat forecasts read only the
 * weigh-ins from that day on, and stop at the goal weight on the profile.
 */
export default function WeightPlanCard({
  settings,
  onSaved,
}: {
  settings: SettingsDto;
  onSaved: () => void;
}) {
  const inPart = useInPart();
  const [rate, setRate] = React.useState<number | null>(
    settings.weightPlanKgPerWeek ?? null,
  );
  const [since, setSince] = React.useState(settings.weightPlanStartedOn ?? "");
  const [status, setStatus] = React.useState<{
    ok: boolean;
    text: string;
  } | null>(null);

  React.useEffect(() => {
    setRate(settings.weightPlanKgPerWeek ?? null);
    setSince(settings.weightPlanStartedOn ?? "");
  }, [settings.weightPlanKgPerWeek, settings.weightPlanStartedOn]);

  const goal =
    settings.goalWeightKg == null ? null : formatKg(settings.goalWeightKg);

  const save = async (
    weightPlanKgPerWeek: number | null,
    weightPlanStartedOn: string | null,
  ) => {
    try {
      await saveSettings({ weightPlanKgPerWeek, weightPlanStartedOn });
      setStatus({
        ok: true,
        text:
          weightPlanKgPerWeek === null
            ? "Weight plan cleared. Bodyweight and body fat are not forecast without one."
            : `Saved. ${Number(weightPlanKgPerWeek.toFixed(2))} kg a week from ${weightPlanStartedOn} to ${goal}.`,
      });
      onSaved();
    } catch (error) {
      setStatus({ ok: false, text: (error as Error).message });
    }
  };

  const submit = async (event: React.FormEvent) => {
    event.preventDefault();
    if (rate === null || !(rate > 0 && rate <= MAX_KG_PER_WEEK)) {
      setStatus({
        ok: false,
        text: `The loss is more than 0 and at most ${MAX_KG_PER_WEEK} kg a week.`,
      });
      return;
    }
    if (!/^\d{4}-\d{2}-\d{2}$/.test(since)) {
      setStatus({ ok: false, text: "Pick the day the plan began." });
      return;
    }
    await save(rate, since);
  };

  return (
    <Card variant="outlined">
      <CardContent>
        {!inPart && <Typography variant="h6">Weight plan</Typography>}
        <Typography variant="body2" sx={{ mb: 2 }}>
          The day your cut began and its kilograms a week, as Lose It holds
          them. The dev box reads them from Lose It&apos;s export at most once a
          day and at least once a week, and the next read replaces a change made
          here. Two Goals tab forecasts read it, from the weigh-ins since that
          day. Bodyweight stops at{" "}
          {goal === null
            ? "the goal weight, which the profile does not have yet"
            : `${goal}, the goal weight on the profile`}
          . Body fat runs on at this rate to the weight that gives the body fat
          goal. The running forecasts do not read it.
        </Typography>

        <form onSubmit={submit}>
          <Stack
            direction={{ xs: "column", sm: "row" }}
            spacing={2}
            sx={{ alignItems: { sm: "flex-start" } }}
          >
            <UnitField
              label="Loss"
              quantity="massRate"
              value={rate}
              onChange={setRate}
              placeholder="0.7"
              size="small"
            />
            <TextField
              label="Began"
              type="date"
              value={since}
              onChange={(e) => setSince(e.target.value)}
              slotProps={{ inputLabel: { shrink: true } }}
              size="small"
            />
            <Button type="submit" variant="outlined">
              Save weight plan
            </Button>
            {settings.weightPlanKgPerWeek != null && (
              <Button onClick={() => void save(null, null)}>Clear</Button>
            )}
          </Stack>
        </form>

        {status && (
          <Alert
            severity={status.ok ? "success" : "error"}
            onClose={() => setStatus(null)}
            sx={{ mt: 2 }}
          >
            {status.text}
          </Alert>
        )}
      </CardContent>
    </Card>
  );
}
