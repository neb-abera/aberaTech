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
  deleteRestingRate,
  fetchRestingRates,
  logRestingRate,
  type RestingRate,
} from "../core/api";

/**
 * Measured resting metabolic rates, each logged on its own and kept. The
 * calories check on the Training tab reads the newest.
 */
export default function RestingRateCard({ onSaved }: { onSaved: () => void }) {
  const [rates, setRates] = React.useState<RestingRate[]>([]);
  const [date, setDate] = React.useState(() => {
    const now = new Date();
    const local = new Date(now.getTime() - now.getTimezoneOffset() * 60_000);
    return local.toISOString().slice(0, 10);
  });
  const [rate, setRate] = React.useState("");
  const [error, setError] = React.useState<string | null>(null);

  const begin = useNewestRead();
  const refresh = React.useCallback(() => {
    const newest = begin();
    fetchRestingRates()
      .then((next) => {
        if (newest()) setRates(next);
      })
      .catch(() => {
        if (newest())
          setError(
            "The resting rates could not be read. Reload the page to try again.",
          );
      });
  }, [begin]);

  React.useEffect(refresh, [refresh]);

  const save = async () => {
    const kcalPerDay = Number(rate.replace(/,/g, ""));
    if (rate.trim() === "" || !Number.isFinite(kcalPerDay)) {
      setError("The resting rate must be a number of kcal a day.");
      return;
    }
    try {
      await logRestingRate(date, kcalPerDay);
      setError(null);
      setRate("");
      refresh();
      onSaved();
    } catch (failure) {
      setError((failure as Error).message || "Could not save the rate.");
    }
  };

  const remove = async (id: string) => {
    try {
      await deleteRestingRate(id);
      refresh();
      onSaved();
    } catch (failure) {
      setError((failure as Error).message || "Could not remove the rate.");
    }
  };

  return (
    <Card variant="outlined">
      <CardContent>
        <Typography variant="h6" sx={{ mb: 0.5 }}>
          Resting metabolic rate
        </Typography>
        <Typography variant="body2" sx={{ color: "text.secondary", mb: 2 }}>
          The energy your body spends at rest, from a breath test. The Calories
          line on the Training tab sets your food against the newest one.
        </Typography>

        <Stack direction={{ xs: "column", sm: "row" }} spacing={2}>
          <TextField
            label="Test date"
            type="date"
            value={date}
            onChange={(event) => setDate(event.target.value)}
            slotProps={{ inputLabel: { shrink: true } }}
          />
          <TextField
            label="Resting rate (kcal a day)"
            value={rate}
            onChange={(event) => setRate(event.target.value)}
            sx={{ width: 220 }}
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
            Save rate
          </Button>
        </Stack>

        {error && (
          <Alert severity="error" sx={{ mt: 2 }} onClose={() => setError(null)}>
            {error}
          </Alert>
        )}

        {rates.length > 0 && (
          <Stack spacing={0.5} sx={{ mt: 2 }}>
            {rates.map((entry, index) => (
              <Stack
                key={entry.id}
                direction="row"
                spacing={1}
                sx={{ alignItems: "center" }}
              >
                <Typography variant="body2" sx={{ minWidth: 200 }}>
                  {`${entry.date}: ${entry.kcalPerDay.toLocaleString("en-US")} kcal a day${index === 0 ? ", in use" : ""}`}
                </Typography>
                <IconButton
                  size="small"
                  aria-label={`Remove the resting rate of ${entry.date}`}
                  onClick={() => void remove(entry.id)}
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
