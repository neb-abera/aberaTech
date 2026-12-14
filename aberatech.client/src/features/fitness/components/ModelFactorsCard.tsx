import ExpandMoreIcon from "@mui/icons-material/ExpandMoreRounded";
import Accordion from "@mui/material/Accordion";
import AccordionDetails from "@mui/material/AccordionDetails";
import AccordionSummary from "@mui/material/AccordionSummary";
import Alert from "@mui/material/Alert";
import FormControlLabel from "@mui/material/FormControlLabel";
import Link from "@mui/material/Link";
import Stack from "@mui/material/Stack";
import Switch from "@mui/material/Switch";
import Typography from "@mui/material/Typography";
import * as React from "react";
import { fetchFactors, type ModelFactor, saveSettings } from "../core/api";

/**
 * The parts of the forecast that are assumptions about the athlete, one
 * switch each. A switch saves at once and the forecasts reload, so each
 * change takes one tap.
 */
export default function ModelFactorsCard({
  onChanged,
}: {
  /** Called after a switch is saved, so the forecasts can reload. */
  onChanged: () => void;
}) {
  const [factors, setFactors] = React.useState<ModelFactor[] | null>(null);
  const [error, setError] = React.useState<string | null>(null);
  const [saving, setSaving] = React.useState(false);

  React.useEffect(() => {
    fetchFactors()
      .then((list) => setFactors(Array.isArray(list) ? list : []))
      .catch((e: unknown) => setError(e instanceof Error ? e.message : String(e)));
  }, []);

  const toggle = async (id: string, on: boolean) => {
    if (!factors) return;
    const next = factors.map((f) => (f.id === id ? { ...f, on } : f));
    setSaving(true);
    setError(null);
    try {
      await saveSettings({
        disabledFactors: next.filter((f) => !f.on).map((f) => f.id),
      });
      setFactors(next);
      onChanged();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setSaving(false);
    }
  };

  const off = factors?.filter((f) => !f.on).map((f) => f.name) ?? [];

  return (
    <Accordion
      disableGutters
      variant="outlined"
      sx={{ "&::before": { display: "none" } }}
    >
      <AccordionSummary
        expandIcon={<ExpandMoreIcon />}
        id="model-factors-header"
        aria-controls="model-factors-content"
      >
        <Typography variant="subtitle1" component="span">
          Model factors
          <Typography
            component="span"
            variant="body2"
            sx={{ color: "text.secondary", ml: 1 }}
          >
            {factors === null
              ? ""
              : off.length === 0
                ? "all on"
                : `off: ${off.join(", ")}`}
          </Typography>
        </Typography>
      </AccordionSummary>
      <AccordionDetails id="model-factors-content" sx={{ pt: 0 }}>
        {error && <Alert severity="error">{error}</Alert>}
        <Stack spacing={1.5}>
          {factors?.map((factor) => (
            <div key={factor.id}>
              <FormControlLabel
                control={
                  <Switch
                    checked={factor.on}
                    disabled={saving}
                    onChange={(_, on) => void toggle(factor.id, on)}
                  />
                }
                label={factor.name}
              />
              <Typography
                variant="body2"
                sx={{ color: "text.secondary", ml: 6.5 }}
              >
                {factor.on ? factor.effect : factor.whenOff} Source:{" "}
                {factor.sourceUrl ? (
                  <Link href={factor.sourceUrl} target="_blank" rel="noreferrer">
                    {factor.source}
                  </Link>
                ) : (
                  factor.source
                )}
                .
              </Typography>
            </div>
          ))}
        </Stack>
      </AccordionDetails>
    </Accordion>
  );
}
