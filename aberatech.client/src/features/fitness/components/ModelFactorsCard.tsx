import ExpandMoreIcon from "@mui/icons-material/ExpandMoreRounded";
import Accordion from "@mui/material/Accordion";
import AccordionDetails from "@mui/material/AccordionDetails";
import AccordionSummary from "@mui/material/AccordionSummary";
import Alert from "@mui/material/Alert";
import FormControlLabel from "@mui/material/FormControlLabel";
import Link from "@mui/material/Link";
import Stack from "@mui/material/Stack";
import Switch from "@mui/material/Switch";
import Table from "@mui/material/Table";
import TableBody from "@mui/material/TableBody";
import TableCell from "@mui/material/TableCell";
import TableHead from "@mui/material/TableHead";
import TableRow from "@mui/material/TableRow";
import * as React from "react";
import Typography from "../../../components/Words";
import {
  type FactorRow,
  fetchFactors,
  type ModelFactor,
  saveSettings,
} from "../core/api";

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
              <FactorDetail factor={factor} />
            </div>
          ))}
        </Stack>
      </AccordionDetails>
    </Accordion>
  );
}

/**
 * What a factor is and what it says about this athlete, collapsed until
 * asked for: his own numbers first, then where they sit in the study behind
 * the factor, then the reasoning, each paragraph with its source.
 */
function FactorDetail({ factor }: { factor: ModelFactor }) {
  const steps = factor.steps ?? [];
  const scale = factor.scale ?? [];
  const about = factor.about ?? [];
  if (steps.length === 0 && scale.length === 0 && about.length === 0) {
    return null;
  }
  return (
    <Accordion
      disableGutters
      elevation={0}
      sx={{ ml: 6.5, mt: 0.5, "&::before": { display: "none" } }}
    >
      <AccordionSummary
        expandIcon={<ExpandMoreIcon />}
        id={`${factor.id}-detail-header`}
        aria-controls={`${factor.id}-detail-content`}
        sx={{ px: 0, minHeight: 0 }}
      >
        <Typography variant="body2" sx={{ fontWeight: 600 }}>
          What it is, and your number
        </Typography>
      </AccordionSummary>
      <AccordionDetails id={`${factor.id}-detail-content`} sx={{ px: 0 }}>
        <Stack spacing={1.5}>
          {steps.length > 0 && (
            <FactorTable caption="On your record" rows={steps} />
          )}
          {scale.length > 0 && (
            <FactorTable
              caption="Where these numbers sit in the study"
              rows={scale}
              headings={["", "VO2max response", "× the average"]}
            />
          )}
          {about.map((note) => (
            <Typography key={note.text} variant="body2">
              {note.text}
              {note.sourceUrl && (
                <>
                  {" "}
                  <Link href={note.sourceUrl} target="_blank" rel="noreferrer">
                    {note.source}
                  </Link>
                  .
                </>
              )}
            </Typography>
          ))}
          <Typography variant="body2" sx={{ color: "text.secondary" }}>
            The switch above sets the starting belief. Your runs set the number,
            and it updates as they come in.
          </Typography>
        </Stack>
      </AccordionDetails>
    </Accordion>
  );
}

function FactorTable({
  caption,
  rows,
  headings,
}: {
  caption: string;
  rows: FactorRow[];
  headings?: [string, string, string];
}) {
  const sources = [
    ...new Map(
      rows
        .filter((row) => row.sourceUrl)
        .map((row) => [row.sourceUrl, row.source]),
    ),
  ];
  return (
    <Stack>
      <Typography variant="body2" sx={{ fontWeight: 600 }}>
        {caption}
      </Typography>
      <Table size="small" sx={{ width: "auto" }}>
        {headings && (
          <TableHead>
            <TableRow>
              {headings.map((heading, i) => (
                <TableCell
                  key={heading || i}
                  align={i === 2 ? "right" : "left"}
                >
                  {heading}
                </TableCell>
              ))}
            </TableRow>
          </TableHead>
        )}
        <TableBody>
          {rows.map((row) => (
            <TableRow key={row.label}>
              <TableCell>{row.label}</TableCell>
              <TableCell sx={{ color: "text.secondary" }}>
                {row.expression}
              </TableCell>
              <TableCell align="right">
                <strong>{row.value}</strong>
              </TableCell>
            </TableRow>
          ))}
        </TableBody>
      </Table>
      {sources.map(([url, name]) => (
        <Typography
          key={url}
          variant="caption"
          sx={{ color: "text.secondary", mt: 0.5 }}
        >
          Source:{" "}
          <Link href={url ?? undefined} target="_blank" rel="noreferrer">
            {name}
          </Link>
        </Typography>
      ))}
    </Stack>
  );
}
