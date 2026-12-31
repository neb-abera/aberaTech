import Box from "@mui/material/Box";
import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
import Stack from "@mui/material/Stack";
import Typography from "@mui/material/Typography";
import type { Summary } from "../core/api";
import { formatPace } from "../core/format";
import { bandEnds, paceRows } from "../core/paceRows";
import { useInPart } from "./Part";
import { beltKmh, DEFAULT_GRADE_PERCENT } from "./TreadmillGradeCard";

// A dot joins a pace to its speed. The dot hangs to the left of the speed, in
// the room the pace leaves after itself. When the speed wraps to a new line
// the dot falls outside the line's left edge, and the line clips it there, so
// no line starts with a dot.
const DOT_ROOM = "0.5em";
const LINE = { overflow: "hidden" } as const;
const SPEED = {
  position: "relative",
  display: "inline-block",
  whiteSpace: "nowrap",
} as const;
const DOT = {
  position: "absolute",
  right: "100%",
  whiteSpace: "pre",
} as const;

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
  const beltSpeed = (flatSecPerKm: number) => beltKmh(flatSecPerKm, grade);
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
          {summary.settings.startVdot.toFixed(1)}. Bands, not laps to hit to the
          second. The km/h is the treadmill speed at {grade}% incline that costs
          the same as the flat pace.
        </Typography>
        <Stack spacing={0.5}>
          {rows.map((row) => (
            <Typography key={row.zone} variant="body2" sx={LINE}>
              <strong>
                {row.zone} · {row.name}:
              </strong>{" "}
              <Box component="span" sx={{ pr: DOT_ROOM }}>
                {row.kind === "lactate"
                  ? formatPace(row.secPerKm)
                  : bandEnds(row).map(formatPace).join(" to ")}
              </Box>{" "}
              <Box component="span" sx={SPEED}>
                <Box component="span" sx={DOT}>
                  {"· "}
                </Box>
                {row.kind === "lactate"
                  ? beltSpeed(row.secPerKm)
                  : bandEnds(row).map(beltSpeed).join(" to ")}{" "}
                km/h
              </Box>{" "}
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
