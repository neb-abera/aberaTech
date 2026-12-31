import Box from "@mui/material/Box";
import Stack from "@mui/material/Stack";
import { useTheme } from "@mui/material/styles";
import Typography from "@mui/material/Typography";
import HoverReadout from "../../../components/HoverReadout";
import type { Durability } from "../core/api";
import MathPanel from "./MathPanel";

const WIDTH = 720;
const HEIGHT = 120;
const MARGIN = { top: 8, right: 8, bottom: 22, left: 36 };

/** One number with the word that goes with it. */
function Figure({
  label,
  value,
  note,
  accent = null,
}: {
  label: string;
  value: string;
  note?: string;
  accent?: Accent | null;
}) {
  return (
    <Box sx={{ minWidth: 120 }}>
      <Typography variant="caption" sx={{ color: "text.secondary" }}>
        {label}
      </Typography>
      <Typography variant="h6" sx={{ lineHeight: 1.2 }}>
        {value}
      </Typography>
      {note && (
        <Typography
          variant="caption"
          // An accent's main shade is a line's color. As 12 px words on the
          // light page success.main is 2.36 to 1 and warning.main 2.72 to 1.
          // The dark shade there and the light shade on the dark page are
          // 6.8 to 1 or more for both. error.light on the dark page is 3.21
          // to 1, and the dark scheme holds no red over 4.5 to 1.
          sx={[
            { color: accent ? `${accent}.dark` : "text.secondary" },
            (theme) =>
              theme.applyStyles(
                "dark",
                accent ? { color: `${accent}.light` } : {},
              ),
          ]}
        >
          {note}
        </Typography>
      )}
    </Box>
  );
}

type Accent = "error" | "success" | "warning";

/** The week's load against the four behind it, in words. */
export function loadVerdict(acwr: number | null): {
  label: string;
  accent: Accent | null;
} {
  if (acwr === null) return { label: "needs 4 weeks of log", accent: null };
  if (acwr > 1.5) return { label: "spike", accent: "error" };
  if (acwr > 1.3) return { label: "ramping", accent: "warning" };
  if (acwr < 0.8) return { label: "well below your usual", accent: "warning" };
  return { label: "in the safe band", accent: "success" };
}

/**
 * How the load is being carried: this week against the four behind it, how
 * evenly it was spread, and how long since a day off from impact.
 */
export default function LoadTrend({ durability }: { durability: Durability }) {
  const theme = useTheme();
  // The variables follow the scheme on the page. theme.palette does not.
  const { palette } = theme.vars ?? theme;
  const verdict = loadVerdict(durability.acwr);
  const top = Math.max(1, ...durability.days.map((d) => d.load));
  const band = (WIDTH - MARGIN.left - MARGIN.right) / durability.days.length;
  const y = (v: number) =>
    HEIGHT - MARGIN.bottom - (v / top) * (HEIGHT - MARGIN.top - MARGIN.bottom);

  return (
    <>
      <Typography variant="body2" sx={{ color: "text.secondary", mb: 2 }}>
        Load is hours weighted by what each heart rate zone costs to recover
        from. A ratio of 0.8 to 1.3 is the safe band, and injury risk climbs
        past 1.5 (Gabbett). Monotony is the week&apos;s mean daily load over its
        spread. Over 2.0, hard and easy days are too alike (Foster).
      </Typography>

      <Stack
        direction="row"
        spacing={3}
        sx={{ flexWrap: "wrap", rowGap: 2, mb: 2 }}
      >
        <Figure
          label="Last 7 days ÷ 4-week average"
          value={durability.acwr === null ? "n/a" : durability.acwr.toFixed(2)}
          note={`${durability.acuteLoad.toFixed(1)} against ${durability.chronicLoad.toFixed(1)}, ${verdict.label}`}
          accent={verdict.accent}
        />
        <Figure
          label="Monotony"
          value={
            durability.monotony === null
              ? "n/a"
              : durability.monotony.toFixed(1)
          }
          note={
            durability.weeklyStrain === null
              ? undefined
              : `strain ${durability.weeklyStrain.toFixed(1)}`
          }
        />
        <Figure
          label="Days running or rucking in a row"
          value={`${durability.impactStreakDays}`}
          note={`rest days in the last 7: ${durability.restDaysLast7}`}
        />
      </Stack>

      <svg
        viewBox={`0 0 ${WIDTH} ${HEIGHT}`}
        width="100%"
        role="img"
        aria-label="Daily training load over the last 28 days"
      >
        <text
          x={MARGIN.left - 6}
          y={y(top) + 4}
          textAnchor="end"
          fontSize={11}
          fill={palette.text.secondary}
        >
          {top.toFixed(1)}
        </text>
        <text
          x={MARGIN.left - 6}
          y={y(0) + 4}
          textAnchor="end"
          fontSize={11}
          fill={palette.text.secondary}
        >
          0
        </text>
        {durability.days.map((day, i) => (
          <rect
            key={day.date}
            x={MARGIN.left + i * band + 1}
            y={y(day.load)}
            width={Math.max(1, band - 2)}
            height={y(0) - y(day.load)}
            fill={
              i >= durability.days.length - 7
                ? palette.primary.main
                : palette.text.disabled
            }
            opacity={day.impact ? 1 : 0.6}
          >
            <title>{`${day.date}: ${day.load.toFixed(2)}${day.impact ? " (impact)" : ""}`}</title>
          </rect>
        ))}
        <text
          x={MARGIN.left}
          y={HEIGHT - 6}
          fontSize={11}
          fill={palette.text.secondary}
        >
          {durability.days[0]?.date ?? ""}
        </text>
        <text
          x={WIDTH - MARGIN.right}
          y={HEIGHT - 6}
          textAnchor="end"
          fontSize={11}
          fill={palette.text.secondary}
        >
          {durability.days[durability.days.length - 1]?.date ?? ""}
        </text>
        <HoverReadout
          width={WIDTH}
          left={MARGIN.left}
          top={MARGIN.top}
          right={WIDTH - MARGIN.right}
          bottom={y(0)}
          points={durability.days.map((day, i) => ({
            x: MARGIN.left + (i + 0.5) * band,
            y: y(day.load),
            lines: [
              day.date,
              `load ${day.load.toFixed(2)} easy-hour equivalents`,
              day.impact ? "impact day" : "no impact",
            ],
          }))}
        />
      </svg>

      <MathPanel title="How the load was read" steps={durability.steps} />
    </>
  );
}
