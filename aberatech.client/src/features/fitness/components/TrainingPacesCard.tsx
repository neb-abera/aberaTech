import Box from "@mui/material/Box";
import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
import Stack from "@mui/material/Stack";
import Typography from "@mui/material/Typography";
import { kmhFromSecPerKm, speedLabel } from "../../pace/core/scale";
import type { Summary } from "../core/api";
import { formatPace } from "../core/format";
import { useInPart } from "./Part";
import { beltPace, DEFAULT_GRADE_PERCENT } from "./TreadmillGradeCard";

/**
 * The pace each kind of session should be run at: a prescription, so it lives
 * on the Plan tab. His logged lactate threshold pace follows the bands. It is
 * a measurement, so it is one pace and no band.
 */
export default function TrainingPacesCard({ summary }: { summary: Summary }) {
  const inPart = useInPart();
  if (summary.trainingPaces.length === 0) return null;
  const grade = summary.settings.treadmillGradePercent ?? DEFAULT_GRADE_PERCENT;
  const beltSpeed = (flatSecPerKm: number) =>
    speedLabel(kmhFromSecPerKm(beltPace(flatSecPerKm, grade)));
  const lactate = summary.settings.ltSecondsPerKm;
  return (
    <Card variant="outlined">
      <CardContent>
        {!inPart && (
          <Typography variant="h6">
            Today&apos;s training paces (Daniels)
          </Typography>
        )}
        <Typography variant="body2" sx={{ color: "text.secondary", mb: 1 }}>
          Prescriptions, not predictions: the pace each kind of session should
          happen at, from your current VDOT{" "}
          {summary.settings.startVdot.toFixed(0)}. Bands, not laps to hit to the
          second. The km/h is the treadmill speed at {grade}% incline that costs
          the same as the flat pace.
        </Typography>
        <Stack spacing={0.5}>
          {summary.trainingPaces.map((pace) => (
            <Typography key={pace.zone} variant="body2">
              <strong>
                {pace.zone} · {pace.name}:
              </strong>{" "}
              {formatPace(pace.slowSecPerKm)} to {formatPace(pace.fastSecPerKm)}{" "}
              <Box component="span" sx={{ whiteSpace: "nowrap" }}>
                · {beltSpeed(pace.slowSecPerKm)} to{" "}
                {beltSpeed(pace.fastSecPerKm)} km/h
              </Box>{" "}
              <Typography
                component="span"
                variant="caption"
                sx={{ color: "text.secondary" }}
              >
                {pace.purpose}
              </Typography>
            </Typography>
          ))}
          {lactate != null && (
            <Typography variant="body2">
              <strong>LT · Lactate threshold:</strong> {formatPace(lactate)}{" "}
              <Box component="span" sx={{ whiteSpace: "nowrap" }}>
                · {beltSpeed(lactate)} km/h
              </Box>{" "}
              <Typography
                component="span"
                variant="caption"
                sx={{ color: "text.secondary" }}
              >
                the pace you logged from your test, on the Data tab
              </Typography>
            </Typography>
          )}
        </Stack>
      </CardContent>
    </Card>
  );
}
