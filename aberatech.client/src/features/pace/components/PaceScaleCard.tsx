import Stack from "@mui/material/Stack";
import Typography from "@mui/material/Typography";
import * as React from "react";
import type { Summary } from "../../fitness/core/api";
import { ownMarks } from "../core/scale";
import PaceScale from "./PaceScale";

/**
 * The pace scale with the owner's marks, read from the fitness summary the
 * console already holds. It sits in the console's Pace tab beside the
 * training paces and the pace calculator.
 */
export default function PaceScaleCard({ summary }: { summary: Summary }) {
  const own = React.useMemo(
    () =>
      ownMarks({
        fieldTests: summary.fieldTests,
        efforts: summary.efforts ?? [],
        trainingPaces: summary.trainingPaces,
        ltSecPerKm: summary.settings.ltSecondsPerKm,
      }),
    [summary],
  );

  return (
    <Stack spacing={2}>
      <PaceScale own={own} />
      <Typography variant="body2" sx={{ fontWeight: 700 }}>
        min/km = 60 ÷ km/h. min/mile = min/km × 1.61. 400 m lap = min/km × 0.4.
      </Typography>
      <Typography variant="body2" color="text.secondary">
        Faster is higher. Bold paces are the anchors to memorize. Blue marks are
        mine, orange marks are records, and green marks are road speeds. The
        gray band is a typical gym treadmill’s top speed, 20 to 25 km/h. My
        marks come from the fitness console: the newest aerobic threshold test,
        the three newest races or AFT 2-miles, the training paces it sets from
        them, and the lactate threshold pace I logged. Records are men’s, as of
        2026.
      </Typography>
    </Stack>
  );
}
