import { useTheme } from "@mui/material/styles";
import HoverReadout from "../../../components/HoverReadout";
import useWidth from "../../../components/useWidth";
import type { Sensitivity } from "../core/api";
import { formatSeconds } from "../core/format";

/** A row is a line of words with its bar under it. */
const ROW = 48;
const BAR = { top: 18, height: 20 };
const MARGIN = { top: 26, bottom: 20 };

function label(sensitivity: Sensitivity): string {
  const { factor, lowValue, highValue } = sensitivity;
  // The unit comes once, after the range, so the label fits beside the bars.
  const range = (scale: number, places: number, unit: string) =>
    `${(lowValue * scale).toFixed(places)} → ${(highValue * scale).toFixed(places)}${unit}`;
  switch (factor) {
    case "Compliance":
      return range(100, 0, "%");
    case "Months":
      return range(1, 0, "mo");
    case "RaceMassKg":
      return range(1, 1, " kg");
    default:
      return range(1, 1, "h");
  }
}

/**
 * How much race time each factor is worth across the range it could plausibly
 * take, longest bar first.
 *
 * This is the picture that answers "what should I change". It does so not by ranking
 * factors by how much they matter in principle, but by how much they move
 * *this* athlete's *this* race, from where they actually are. A bar that runs
 * left of the current prediction is time gained.
 */
export default function Tornado({
  sensitivities,
  baselineSeconds,
}: {
  sensitivities: Sensitivity[];
  baselineSeconds: number;
}) {
  const theme = useTheme();
  const [chart, width] = useWidth();
  // The variables follow the scheme on the page. theme.palette does not.
  const { palette } = theme.vars ?? theme;
  if (sensitivities.length === 0) {
    return null;
  }

  const height = MARGIN.top + MARGIN.bottom + sensitivities.length * ROW;
  const seconds = sensitivities
    .flatMap((s) => [s.lowSeconds, s.highSeconds])
    .concat(baselineSeconds);
  const lo = Math.min(...seconds);
  const hi = Math.max(...seconds);
  const span = hi - lo || 1;

  const x = (value: number) => ((value - lo) / span) * width;

  return (
    <svg
      ref={chart}
      viewBox={`0 0 ${width} ${height}`}
      width="100%"
      role="img"
      aria-label="Race time moved by each factor across its plausible range, largest first"
    >
      <text
        // Half of the word's width stays inside the drawing at either end.
        x={Math.min(Math.max(x(baselineSeconds), 34), width - 34)}
        y={14}
        fontSize={12}
        textAnchor="middle"
        fill={palette.text.secondary}
      >
        now {formatSeconds(baselineSeconds)}
      </text>

      {sensitivities.map((sensitivity, index) => {
        const y = MARGIN.top + index * ROW;
        const left = Math.min(sensitivity.lowSeconds, sensitivity.highSeconds);
        const right = Math.max(sensitivity.lowSeconds, sensitivity.highSeconds);
        const faster = Math.min(left, baselineSeconds);

        return (
          <g key={sensitivity.factor}>
            <text x={0} y={y + 12} fontSize={12} fill={palette.text.primary}>
              {sensitivity.label}
            </text>
            {/* The half that buys time, then the half that costs it. */}
            <rect
              x={x(faster)}
              y={y + BAR.top}
              width={Math.max(1, x(baselineSeconds) - x(faster))}
              height={BAR.height}
              fill={palette.success.main}
              opacity={0.65}
            />
            <rect
              x={x(Math.min(baselineSeconds, right))}
              y={y + BAR.top}
              width={Math.max(
                1,
                x(right) - x(Math.min(baselineSeconds, right)),
              )}
              height={BAR.height}
              fill={palette.warning.main}
              opacity={0.55}
            />
            <text
              x={width - 2}
              y={y + 12}
              fontSize={12}
              textAnchor="end"
              fill={palette.text.secondary}
            >
              {label(sensitivity)} · {Math.round(sensitivity.swing)}s
            </text>
            <line
              x1={x(baselineSeconds)}
              x2={x(baselineSeconds)}
              y1={y + BAR.top - 3}
              y2={y + BAR.top + BAR.height + 3}
              stroke={palette.text.secondary}
              strokeDasharray="3 3"
            />
          </g>
        );
      })}

      <text x={0} y={height - 6} fontSize={12} fill={palette.text.secondary}>
        {formatSeconds(lo)} (faster)
      </text>
      <text
        x={width - 2}
        y={height - 6}
        fontSize={12}
        textAnchor="end"
        fill={palette.text.secondary}
      >
        {formatSeconds(hi)} (slower)
      </text>
      <HoverReadout
        axis="y"
        width={width}
        left={0}
        top={MARGIN.top}
        right={width}
        bottom={height - MARGIN.bottom}
        points={sensitivities.map((s, index) => ({
          x: x(baselineSeconds),
          y: MARGIN.top + index * ROW + BAR.top + BAR.height / 2,
          lines: [
            s.label,
            label(s),
            `race time ${formatSeconds(s.lowSeconds)} to ${formatSeconds(s.highSeconds)}`,
            `now ${formatSeconds(baselineSeconds)}, swing ${Math.round(s.swing)} s`,
          ],
        }))}
      />
    </svg>
  );
}
