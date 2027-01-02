import { useTheme } from "@mui/material/styles";
import AccentWord from "../../../components/AccentWord";
import HoverReadout, { monthsFromNow } from "../../../components/HoverReadout";
import useWidth, { heightFor } from "../../../components/useWidth";
import type { ProjectionPoint } from "../core/api";
import { formatSeconds } from "../core/format";

const MARGIN = { top: 20, right: 20, bottom: 30, left: 48 };

/**
 * Predicted race time over the coming months, with the 80% band around it.
 *
 * Faster is up, because that is the direction improvement feels like; the axis
 * is therefore inverted against the numbers, and labeled in times rather than
 * seconds so nobody has to do the conversion in their head.
 */
export default function FanChart({
  fan,
  targetSeconds,
  atMonths,
}: {
  fan: ProjectionPoint[];
  targetSeconds: number | null;
  atMonths: number;
}) {
  const theme = useTheme();
  const [chart, width] = useWidth();
  const height = heightFor(width, 200, 260);
  // The variables follow the scheme on the page. theme.palette does not.
  const { palette } = theme.vars ?? theme;
  if (fan.length < 2) {
    return null;
  }

  const values = fan
    .flatMap((p) => [p.low, p.high])
    .concat(targetSeconds === null ? [] : [targetSeconds]);
  const fastest = Math.min(...values);
  const slowest = Math.max(...values);
  const pad = (slowest - fastest) * 0.08 || 10;

  const months = fan[fan.length - 1].months || 1;
  const x = (m: number) =>
    MARGIN.left + (m / months) * (width - MARGIN.left - MARGIN.right);
  // Inverted: a smaller number of seconds sits higher.
  const y = (seconds: number) =>
    MARGIN.top +
    ((seconds - (fastest - pad)) / (slowest + pad - (fastest - pad))) *
      (height - MARGIN.top - MARGIN.bottom);

  const line = fan
    .map(
      (p, i) =>
        `${i === 0 ? "M" : "L"}${x(p.months).toFixed(1)} ${y(p.vdot).toFixed(1)}`,
    )
    .join(" ");

  const band = [
    ...fan.map(
      (p, i) =>
        `${i === 0 ? "M" : "L"}${x(p.months).toFixed(1)} ${y(p.low).toFixed(1)}`,
    ),
    ...fan
      .slice()
      .reverse()
      .map((p) => `L${x(p.months).toFixed(1)} ${y(p.high).toFixed(1)}`),
    "Z",
  ].join(" ");

  const gridlines = [fastest, (fastest + slowest) / 2, slowest];

  return (
    <svg
      ref={chart}
      viewBox={`0 0 ${width} ${height}`}
      width="100%"
      role="img"
      aria-label="Predicted race time over the coming months, with its 80% interval"
    >
      {gridlines.map((seconds) => (
        <g key={seconds}>
          <line
            x1={MARGIN.left}
            x2={width - MARGIN.right}
            y1={y(seconds)}
            y2={y(seconds)}
            stroke={palette.divider}
          />
          <text
            x={MARGIN.left - 8}
            y={y(seconds) + 4}
            fontSize={12}
            textAnchor="end"
            fill={palette.text.secondary}
          >
            {formatSeconds(seconds)}
          </text>
        </g>
      ))}

      <path d={band} fill={palette.primary.main} opacity={0.18} />
      <path
        d={line}
        stroke={palette.primary.main}
        strokeWidth={2}
        fill="none"
      />

      {targetSeconds !== null && (
        <g>
          <line
            x1={MARGIN.left}
            x2={width - MARGIN.right}
            y1={y(targetSeconds)}
            y2={y(targetSeconds)}
            // The line takes its word's shade.
            stroke={palette.accentText.warning}
            strokeDasharray="4 4"
          />
          <AccentWord
            accent="warning"
            x={MARGIN.left + 4}
            y={y(targetSeconds) - 5}
            fontSize={12}
          >
            target
          </AccentWord>
        </g>
      )}

      <line
        x1={x(atMonths)}
        x2={x(atMonths)}
        y1={MARGIN.top}
        y2={height - MARGIN.bottom}
        stroke={palette.text.secondary}
        strokeDasharray="2 4"
      />

      {[0, months / 2, months].map((m) => (
        <text
          key={m}
          x={x(m)}
          y={height - 12}
          fontSize={12}
          textAnchor="middle"
          fill={palette.text.secondary}
        >
          +{m.toFixed(0)}mo
        </text>
      ))}
      <HoverReadout
        width={width}
        left={MARGIN.left}
        top={MARGIN.top}
        right={width - MARGIN.right}
        bottom={height - MARGIN.bottom}
        points={fan.map((p) => ({
          x: x(p.months),
          y: y(p.vdot),
          lines: [
            monthsFromNow(p.months),
            `race time ${formatSeconds(p.vdot)}`,
            `80% range: ${formatSeconds(p.low)} to ${formatSeconds(p.high)}`,
          ],
        }))}
      />
    </svg>
  );
}
