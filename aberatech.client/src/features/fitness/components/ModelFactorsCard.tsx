import ExpandMoreIcon from "@mui/icons-material/ExpandMoreRounded";
import Accordion from "@mui/material/Accordion";
import AccordionDetails from "@mui/material/AccordionDetails";
import AccordionSummary from "@mui/material/AccordionSummary";
import Alert from "@mui/material/Alert";
import FormControlLabel from "@mui/material/FormControlLabel";
import Link from "@mui/material/Link";
import Slider from "@mui/material/Slider";
import Stack from "@mui/material/Stack";
import Switch from "@mui/material/Switch";
import Table from "@mui/material/Table";
import TableBody from "@mui/material/TableBody";
import TableCell from "@mui/material/TableCell";
import TableRow from "@mui/material/TableRow";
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

  const reload = React.useCallback(() => {
    fetchFactors()
      .then((list) => setFactors(Array.isArray(list) ? list : []))
      .catch((e: unknown) =>
        setError(e instanceof Error ? e.message : String(e)),
      );
  }, []);

  React.useEffect(reload, [reload]);

  // The slider moves at once. The share saves when the drag ends, then the
  // card's arithmetic and the forecasts reload.
  const saveShare = async (share: number) => {
    setSaving(true);
    setError(null);
    try {
      await saveSettings({ naturalAbilityShare: share });
      reload();
      onChanged();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      reload();
    } finally {
      setSaving(false);
    }
  };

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
                  <Link
                    href={factor.sourceUrl}
                    target="_blank"
                    rel="noreferrer"
                  >
                    {factor.source}
                  </Link>
                ) : (
                  factor.source
                )}
                .
              </Typography>
              {factor.on && typeof factor.share === "number" && (
                <Stack sx={{ ml: 6.5, mt: 1, maxWidth: 420 }}>
                  <Typography variant="body2" id={`${factor.id}-share`}>
                    How much applies:{" "}
                    <strong>{Math.round(factor.share * 100)}%</strong>
                  </Typography>
                  <Slider
                    aria-labelledby={`${factor.id}-share`}
                    min={0}
                    max={100}
                    step={5}
                    value={Math.round(factor.share * 100)}
                    valueLabelDisplay="auto"
                    valueLabelFormat={(v) => `${v}%`}
                    onChange={(_, v) =>
                      setFactors(
                        (list) =>
                          list?.map((f) =>
                            f.id === factor.id
                              ? { ...f, share: (v as number) / 100 }
                              : f,
                          ) ?? null,
                      )
                    }
                    onChangeCommitted={(_, v) =>
                      void saveShare((v as number) / 100)
                    }
                  />
                  <Typography
                    variant="caption"
                    sx={{ color: "text.secondary" }}
                  >
                    The percent is not a score. It is how much of your own
                    result to trust. 0% uses the model's default untrained
                    level, VDOT 38. 100% uses your result on little training,
                    carried to today. The table below says where each sits among
                    men your age.
                  </Typography>
                </Stack>
              )}
              {factor.steps && factor.steps.length > 0 && (
                <Table size="small" sx={{ ml: 6.5, mt: 1, width: "auto" }}>
                  <TableBody>
                    {factor.steps.map((step) => (
                      <TableRow key={step.label}>
                        <TableCell>{step.label}</TableCell>
                        <TableCell sx={{ color: "text.secondary" }}>
                          {step.expression}
                        </TableCell>
                        <TableCell align="right">
                          <strong>{step.value}</strong>
                        </TableCell>
                      </TableRow>
                    ))}
                  </TableBody>
                </Table>
              )}
              {factor.scale && factor.scale.length > 0 && (
                <Stack sx={{ ml: 6.5, mt: 1.5 }}>
                  <Typography variant="body2" sx={{ fontWeight: 600 }}>
                    Where these levels sit
                  </Typography>
                  <Table size="small" sx={{ width: "auto" }}>
                    <TableBody>
                      {factor.scale.map((row) => (
                        <TableRow key={row.label}>
                          <TableCell>{row.label}</TableCell>
                          <TableCell sx={{ color: "text.secondary" }}>
                            {row.expression}
                          </TableCell>
                          <TableCell align="right">{row.value}</TableCell>
                        </TableRow>
                      ))}
                    </TableBody>
                  </Table>
                  <Typography
                    variant="caption"
                    sx={{ color: "text.secondary", mt: 0.5 }}
                  >
                    Percentiles: measured treadmill VO2max of 4,611 men,{" "}
                    <Link
                      href="https://pmc.ncbi.nlm.nih.gov/articles/PMC4919021/"
                      target="_blank"
                      rel="noreferrer"
                    >
                      FRIEND, Kaminsky, Arena, and Myers 2015, Table 3
                    </Link>
                    . VDOT is VO2max read from race times at average running
                    economy, so placing a VDOT on this table is an
                    approximation.
                  </Typography>
                </Stack>
              )}
            </div>
          ))}
        </Stack>
      </AccordionDetails>
    </Accordion>
  );
}
