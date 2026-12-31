import Box from "@mui/material/Box";
import Stack from "@mui/material/Stack";
import Typography from "@mui/material/Typography";
import type { Summary } from "../../fitness/core/api";
import { ownMarks } from "../core/scale";
import PaceScale from "./PaceScale";

/**
 * The pace scale with the owner's marks, read from the fitness summary the
 * console already holds. It sits in the console's Pace tab beside the
 * training paces and the pace calculator.
 */
export default function PaceScaleCard({ summary }: { summary: Summary }) {
  const own = ownMarks({
    fieldTests: summary.fieldTests,
    efforts: summary.efforts ?? [],
    trainingPaces: summary.trainingPaces,
    ltSecPerKm: summary.settings.ltSecondsPerKm,
  });

  return (
    <Stack spacing={2}>
      {/* A phone scrolls the scale sideways. The box takes focus so the
          keyboard can scroll it too. */}
      <Box
        sx={{ overflowX: "auto" }}
        tabIndex={0}
        role="region"
        aria-label="Pace scale. Scrolls sideways on a narrow screen."
      >
        <Box sx={{ minWidth: 660 }}>
          <PaceScale own={own} />
        </Box>
      </Box>
      <Typography variant="body2" sx={{ fontWeight: 700 }}>
        min/km = 60 ÷ km/h. min/mile = min/km × 1.61. 400 m lap = min/km × 0.4.
      </Typography>
      <Typography variant="body2" color="text.secondary">
        Faster is higher. Bold paces are the anchors to memorize. The gray band
        is a typical gym treadmill’s top speed, 20 to 25 km/h. My marks come
        from the fitness console: the newest aerobic threshold test, the three
        newest races or AFT 2-miles, the training paces it sets from them, and
        the lactate threshold pace I logged. Records are men’s, as of 2026.
      </Typography>
    </Stack>
  );
}
