import Stack from "@mui/material/Stack";
import ToggleButton from "@mui/material/ToggleButton";
import ToggleButtonGroup from "@mui/material/ToggleButtonGroup";
import * as React from "react";
import Typography from "../../../components/Words";
import type { DayVolume, WeekVolume } from "../core/api";
import { RollingVolumeChart, rollingSums, VolumeChart } from "./charts";

type View = "rolling" | "weeks";

/** The last seven days, the seven before, and the last 28 as a weekly average. */
export function enduranceTotals(days: DayVolume[]) {
  const seven = rollingSums(days, 7);
  const month = rollingSums(days, 28);
  return {
    last7: seven[seven.length - 1] ?? 0,
    previous7: seven[seven.length - 8] ?? 0,
    perWeek28: (month[month.length - 1] ?? 0) / 4,
  };
}

/**
 * Minutes of running and rucking. Rolling windows lead: a seven-day block
 * is the same length every day. Calendar weeks are the alternate.
 */
export default function EnduranceTrend({
  days,
  weeks,
}: {
  days: DayVolume[];
  weeks: WeekVolume[];
}) {
  const [view, setView] = React.useState<View>("rolling");
  const { last7, previous7, perWeek28 } = enduranceTotals(days);

  return (
    <>
      <Stack
        direction="row"
        sx={{
          justifyContent: "space-between",
          alignItems: "center",
          flexWrap: "wrap",
          gap: 1,
          mb: 1,
        }}
      >
        <Typography variant="body2">
          {view === "rolling" ? (
            <>
              Running and rucking: last 7 days{" "}
              <strong>{Math.round(last7)} min</strong>, 7 before{" "}
              {Math.round(previous7)} min, 28-day average{" "}
              <strong>{Math.round(perWeek28)} min a week</strong>.
            </>
          ) : (
            "Running and rucking minutes per calendar week, Monday to Sunday."
          )}
        </Typography>
        <ToggleButtonGroup
          size="small"
          exclusive
          value={view}
          onChange={(_, next: View | null) => next && setView(next)}
          aria-label="How endurance minutes are grouped"
        >
          <ToggleButton value="rolling">Rolling</ToggleButton>
          <ToggleButton value="weeks">By week</ToggleButton>
        </ToggleButtonGroup>
      </Stack>
      {view === "rolling" ? (
        <>
          <Typography
            variant="caption"
            sx={{ color: "text.secondary", display: "block", mb: 1 }}
          >
            Solid line: each day&apos;s last 7 days. Dotted line: the last 28
            days, per week.
          </Typography>
          <RollingVolumeChart days={days} />
        </>
      ) : (
        <VolumeChart weeks={weeks} />
      )}
    </>
  );
}
