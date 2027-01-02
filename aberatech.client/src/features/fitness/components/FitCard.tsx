import Accordion from "@mui/material/Accordion";
import AccordionDetails from "@mui/material/AccordionDetails";
import AccordionSummary from "@mui/material/AccordionSummary";
import Chip from "@mui/material/Chip";
import Stack from "@mui/material/Stack";
import Table from "@mui/material/Table";
import TableBody from "@mui/material/TableBody";
import TableCell from "@mui/material/TableCell";
import TableHead from "@mui/material/TableHead";
import TableRow from "@mui/material/TableRow";
import Typography, { keepDates } from "../../../components/Words";
import type { EvidenceWindow, Prediction, PriorShift } from "../core/api";
import { formatDistance, formatSeconds } from "../core/format";
import Background from "./Background";
import MathPanel from "./MathPanel";
import { formatAltitude } from "./raceDistances";

/** One fitted parameter, said plainly when the data has not moved it. */
function parameterSentence(
  name: string,
  value: string,
  low: string,
  high: string,
  prior: PriorShift | null,
  digits: number,
): string {
  if (prior && !prior.moved) {
    return `Your data has not yet moved your ${name} from the average: ${value} (${low} to ${high}), against a starting belief of ${prior.priorMean.toFixed(digits)} ± ${prior.priorSd.toFixed(digits)}.`;
  }
  return `Your ${name} is ${value} (${low} to ${high}).`;
}

/** Which months and tests the fit reads, and why. */
export function EvidencePanel({ evidence }: { evidence: EvidenceWindow }) {
  return (
    <>
      <Typography variant="body2" sx={{ color: "text.secondary" }}>
        {evidence.why}
      </Typography>
      {evidence.tests.length > 0 && (
        <Table
          size="small"
          sx={{ mt: 1 }}
          aria-label="Races and time trials in the evidence"
        >
          <TableHead>
            <TableRow>
              <TableCell>Date</TableCell>
              <TableCell>Race or time trial</TableCell>
              <TableCell align="right">Time</TableCell>
              <TableCell align="right">VDOT at sea level</TableCell>
            </TableRow>
          </TableHead>
          <TableBody>
            {evidence.tests.map((test) => (
              <TableRow key={`${test.date}|${test.name}`}>
                <TableCell sx={{ whiteSpace: "nowrap" }}>{test.date}</TableCell>
                <TableCell>
                  {test.name}
                  <Typography
                    variant="caption"
                    sx={{ display: "block", color: "text.secondary" }}
                  >
                    {formatDistance(test.distanceMeters)} at{" "}
                    {formatAltitude(test.altitudeMeters)}
                  </Typography>
                </TableCell>
                <TableCell align="right">
                  {formatSeconds(test.seconds)}
                </TableCell>
                <TableCell align="right">{test.vdot.toFixed(1)}</TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
      {evidence.months.length > 0 && (
        <Accordion disableGutters variant="outlined" sx={{ mt: 1 }}>
          <AccordionSummary aria-controls="evidence-months">
            <Typography variant="body2">
              Which months count (
              {evidence.months.filter((m) => m.counts).length} of{" "}
              {evidence.months.length})
            </Typography>
          </AccordionSummary>
          <AccordionDetails id="evidence-months">
            <Table size="small">
              <TableHead>
                <TableRow>
                  <TableCell>Month</TableCell>
                  <TableCell align="right">Days with a run</TableCell>
                  <TableCell>Counts</TableCell>
                  <TableCell>Why</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {evidence.months.map((month) => (
                  <TableRow key={month.month}>
                    <TableCell sx={{ whiteSpace: "nowrap" }}>
                      {month.month}
                    </TableCell>
                    <TableCell align="right">{month.runs}</TableCell>
                    <TableCell>{month.counts ? "Yes" : "No"}</TableCell>
                    <TableCell>{keepDates(month.why)}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </AccordionDetails>
        </Accordion>
      )}
    </>
  );
}

export default function FitCard({ prediction }: { prediction: Prediction }) {
  const fit = prediction.fit;
  const fitted = fit.observations >= 4;
  const unmoved =
    fit.ratePrior !== null &&
    !fit.ratePrior.moved &&
    fit.responsivenessPrior !== null &&
    !fit.responsivenessPrior.moved;

  return (
    <Background title="The model, fitted to you">
      {fit.evidence && <EvidencePanel evidence={fit.evidence} />}
      <Typography variant="body2" sx={{ color: "text.secondary", mt: 1 }}>
        The evidence holds {fit.observations} observation
        {fit.observations === 1 ? "" : "s"}, {fit.timeTrials} of them races or
        time trials. Each number below is the posterior median, with its middle
        80%.{" "}
        {parameterSentence(
          "approach rate",
          `${fit.ratePerMonth.toFixed(3)} per month`,
          fit.rateLow.toFixed(3),
          fit.rateHigh.toFixed(3),
          fit.ratePrior,
          3,
        )}{" "}
        {parameterSentence(
          "responsiveness",
          `${fit.responsiveness.toFixed(2)} times the reference athlete`,
          fit.responsivenessLow.toFixed(2),
          fit.responsivenessHigh.toFixed(2),
          fit.responsivenessPrior,
          2,
        )}
        {unmoved &&
          " A race or time trial sets your level. Responsiveness needs months of running after it."}
        {fitted && (
          <>
            {" "}
            The least-squares fit that starts the sampler explains{" "}
            <strong>{(fit.rSquared * 100).toFixed(0)}%</strong> of the variance
            in your measured fitness, with a residual spread of{" "}
            {fit.residualSd.toFixed(1)} VDOT.
          </>
        )}
      </Typography>
      <Stack
        direction="row"
        spacing={1}
        useFlexGap
        sx={{ mt: 1, flexWrap: "wrap", rowGap: 1 }}
      >
        <Chip
          size="small"
          label={`Measured improvement: ${
            prediction.realityCheck.measuredPacePercent === null
              ? "not enough evidence yet"
              : `${prediction.realityCheck.measuredPacePercent.toFixed(1)}% over ${prediction.realityCheck.measuredOverDays} days`
          }`}
        />
        <Chip
          size="small"
          label={`Model over the next 90 days: ${prediction.realityCheck.modelPacePercentNext90Days.toFixed(1)}%`}
        />
      </Stack>
      <MathPanel steps={fit.steps} title="Show the fit" />
    </Background>
  );
}
