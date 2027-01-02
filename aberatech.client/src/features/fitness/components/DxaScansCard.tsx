import DeleteOutlineIcon from "@mui/icons-material/DeleteOutlineOutlined";
import Alert from "@mui/material/Alert";
import Button from "@mui/material/Button";
import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
import IconButton from "@mui/material/IconButton";
import Stack from "@mui/material/Stack";
import TextField from "@mui/material/TextField";
import * as React from "react";
import Typography from "../../../components/Words";
import { useNewestRead } from "../../../hooks/useNewestRead";
import {
  type BodyFatCalibration,
  deleteDxaScan,
  fetchBodyFatCalibration,
  logDxaScan,
} from "../core/api";
import { formatKg } from "../core/format";
import UnitField from "./UnitField";

const signed = (points: number) =>
  `${points >= 0 ? "+" : "−"}${Math.abs(points).toFixed(1)}`;

/**
 * DXA scans, each logged on its own and kept. The newest one with a scale
 * weigh-in within two days sets the offset every scale reading takes: DXA
 * minus the scale. The arithmetic is shown, because a number on this page
 * shows its work.
 */
export default function DxaScansCard({ onSaved }: { onSaved: () => void }) {
  const [calibration, setCalibration] =
    React.useState<BodyFatCalibration | null>(null);
  const [date, setDate] = React.useState(() => {
    const now = new Date();
    const local = new Date(now.getTime() - now.getTimezoneOffset() * 60_000);
    return local.toISOString().slice(0, 10);
  });
  const [bodyFat, setBodyFat] = React.useState("");
  const [weightKg, setWeightKg] = React.useState<number | null>(null);
  const [error, setError] = React.useState<string | null>(null);

  const begin = useNewestRead();
  const refresh = React.useCallback(() => {
    const newest = begin();
    fetchBodyFatCalibration()
      .then((next) => {
        if (newest()) setCalibration(next);
      })
      .catch(() => {
        if (newest())
          setError(
            "The scans could not be read. Reload the page to try again.",
          );
      });
  }, [begin]);

  React.useEffect(refresh, [refresh]);

  const save = async () => {
    const fat = Number(bodyFat);
    if (bodyFat.trim() === "" || !Number.isFinite(fat)) {
      setError("Body fat must be a number of percent.");
      return;
    }
    if (weightKg !== null && !Number.isFinite(weightKg)) {
      setError("The scan's weight must be a number.");
      return;
    }
    try {
      await logDxaScan(date, fat, weightKg);
      setError(null);
      setBodyFat("");
      setWeightKg(null);
      refresh();
      onSaved();
    } catch (failure) {
      setError((failure as Error).message || "Could not save the scan.");
    }
  };

  const remove = async (id: string) => {
    try {
      await deleteDxaScan(id);
      refresh();
      onSaved();
    } catch (failure) {
      setError((failure as Error).message || "Could not remove the scan.");
    }
  };

  const offset = calibration?.offset ?? null;
  const scans = calibration?.scans ?? [];

  return (
    <Card variant="outlined">
      <CardContent>
        <Typography variant="h6" sx={{ mb: 0.5 }}>
          DXA scans
        </Typography>
        <Typography variant="body2" sx={{ color: "text.secondary", mb: 2 }}>
          A scale reads body fat off by an amount that differs per person. A DXA
          scan measures that amount. Weigh in on the scale the morning of the
          scan, then log the scan's body fat and total mass here.
        </Typography>
        <Typography variant="body2" sx={{ color: "text.secondary", mb: 2 }}>
          Log fat as a share of total mass, the way the scale reports it. A GE
          Lunar report prints two figures. Use Region (%Fat) on the Total row.
          Tissue (%Fat) leaves bone out and reads about 1 point higher.
        </Typography>

        <Stack direction={{ xs: "column", sm: "row" }} spacing={2}>
          <TextField
            label="Scan date"
            type="date"
            value={date}
            onChange={(event) => setDate(event.target.value)}
            slotProps={{ inputLabel: { shrink: true } }}
          />
          <TextField
            label="Body fat (%)"
            value={bodyFat}
            onChange={(event) => setBodyFat(event.target.value)}
            sx={{ width: 140 }}
          />
          <UnitField
            label="Scan weight"
            quantity="mass"
            value={weightKg}
            onChange={setWeightKg}
            helperText="Total Mass on the report"
            sx={{ width: 180 }}
          />
          <Button
            variant="contained"
            onClick={() => void save()}
            sx={{
              alignSelf: "flex-start",
              flexShrink: 0,
              whiteSpace: "nowrap",
            }}
          >
            Save scan
          </Button>
        </Stack>

        {error && (
          <Alert severity="error" sx={{ mt: 2 }} onClose={() => setError(null)}>
            {error}
          </Alert>
        )}

        <Typography
          variant="body2"
          sx={{ mt: 2 }}
          data-testid="body-fat-offset"
        >
          {offset
            ? `Offset ${signed(offset.points)} points: DXA ${offset.dxaPercent.toFixed(1)}% on ${offset.scanDate} minus the scale's ${offset.scalePercent.toFixed(1)}% on ${offset.scaleDate}. Every scale body fat reading takes it. A body fat typed on the weigh-in card does not.`
            : scans.length > 0
              ? "No scale weigh-in within 2 days of a scan, so the scale's readings are shown as the scale gives them."
              : calibration &&
                "No scan logged. The scale's readings are shown as the scale gives them."}
        </Typography>

        {scans.length > 0 && (
          <Stack spacing={0.5} sx={{ mt: 1 }}>
            {scans.map((scan) => (
              <Stack
                key={scan.id}
                direction="row"
                spacing={1}
                sx={{ alignItems: "center" }}
              >
                <Typography variant="body2" sx={{ minWidth: 200 }}>
                  {scan.date}: {scan.bodyFatPercent.toFixed(1)}% body fat
                  {scan.weightKg != null && `, ${formatKg(scan.weightKg)}`}
                </Typography>
                <IconButton
                  size="small"
                  aria-label={`Remove the scan of ${scan.date}`}
                  onClick={() => void remove(scan.id)}
                >
                  <DeleteOutlineIcon fontSize="small" />
                </IconButton>
              </Stack>
            ))}
          </Stack>
        )}
      </CardContent>
    </Card>
  );
}
