import Box from "@mui/material/Box";
import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
import Stack from "@mui/material/Stack";
import Typography from "@mui/material/Typography";
import { kmhFromSecPerKm, speedLabel } from "../../pace/core/scale";
import type { Summary } from "../core/api";
import { formatPace } from "../core/format";
import { bandEnds, paceRows } from "../core/paceRows";
import { useInPart } from "./Part";
import { beltPace, DEFAULT_GRADE_PERCENT } from "./TreadmillGradeCard";

/**
 * The pace each kind of session should be run at, on the Calculators tab. The
 * rows and their order come from paceRows, the same as on the Training tab.
 * Each band reads faster end first in min per km and in km/h, from bandEnds.
 * His logged lactate threshold pace follows T. It is a measurement, so it is
 * one pace and no band, and its caption says where it falls against T.
 */
export default function TrainingPacesCard({ summary }: { summary: Summary }) {
  const inPart = useInPart();
  const rows = paceRows(summary);
  if (rows.length === 0) return null;
  const grade = summary.settings.treadmillGradePercent ?? DEFAULT_GRADE_PERCENT;
  const beltSpeed = (flatSecPerKm: number) =>
    speedLabel(kmhFromSecPerKm(beltPace(flatSecPerKm, grade)));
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
          {rows.map((row) => (
            <Typography key={row.zone} variant="body2">
              <strong>
                {row.zone} · {row.name}:
              </strong>{" "}
              {row.kind === "lactate" ? (
                <>
                  {formatPace(row.secPerKm)}{" "}
                  <Box component="span" sx={{ whiteSpace: "nowrap" }}>
                    · {beltSpeed(row.secPerKm)} km/h
                  </Box>
                </>
              ) : (
                <>
                  {bandEnds(row).map(formatPace).join(" to ")}{" "}
                  <Box component="span" sx={{ whiteSpace: "nowrap" }}>
                    · {bandEnds(row).map(beltSpeed).join(" to ")} km/h
                  </Box>
                </>
              )}{" "}
              <Typography
                component="span"
                variant="caption"
                sx={{ color: "text.secondary" }}
              >
                {row.kind === "lactate"
                  ? `the pace you logged from your test, on the Data tab${
                      row.againstThreshold ? `, ${row.againstThreshold}` : ""
                    }`
                  : row.purpose}
              </Typography>
            </Typography>
          ))}
        </Stack>
      </CardContent>
    </Card>
  );
}
