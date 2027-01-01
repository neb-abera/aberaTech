import { useTheme } from "@mui/material/styles";
import AccentWord from "../../../components/AccentWord";
import HoverReadout, { monthsFromNow } from "../../../components/HoverReadout";
import useWidth, { heightFor } from "../../../components/useWidth";
import type {
  AerobicPoint,
  DayVolume,
  ProjectionPoint,
  WeekVolume,
} from "../core/api";
import { formatPace } from "../core/format";

/**
 * Hand-rolled SVG charts, themed from the MUI palette. Deliberately not a
 * charting dependency: three small charts do not justify one, and the strict
 * CSP stays untouched.
 */

const MARGIN = { top: 16, right: 20, bottom: 32, left: 64 };

/** The height of each chart here, on a phone's card and on a wider one. */
const HEIGHTS = [200, 260] as const;

function scale(
  domainMin: number,
  domainMax: number,
  rangeMin: number,
  rangeMax: number,
) {
  const span = domainMax - domainMin || 1;
  return (value: number) =>
    rangeMin + ((value - domainMin) / span) * (rangeMax - rangeMin);
}

interface AxisProps {
  ticks: { at: number; label: string; anchor?: "start" | "end" }[];
  x?: boolean;
  position: number;
  color: string;
}

function Axis({ ticks, x = false, position, color }: AxisProps) {
  return (
    <g>
      {ticks.map((tick) =>
        x ? (
          <text
            key={tick.label + tick.at}
            x={tick.at}
            y={position}
            textAnchor={tick.anchor ?? "middle"}
            fontSize={12}
            fill={color}
          >
            {tick.label}
          </text>
        ) : (
          <text
            key={tick.label + tick.at}
            x={position}
            y={tick.at + 4}
            textAnchor="end"
            fontSize={12}
            fill={color}
          >
            {tick.label}
          </text>
        ),
      )}
    </g>
  );
}

export function AerobicTrendChart({ points }: { points: AerobicPoint[] }) {
  const theme = useTheme();
  const [chart, width] = useWidth();
  const height = heightFor(width, ...HEIGHTS);
  // The variables follow the scheme on the page. theme.palette does not.
  const { palette } = theme.vars ?? theme;
  if (points.length === 0) {
    return null;
  }

  const paces = points.map((p) => p.medianSecPerKm);
  const lo = Math.min(...paces) - 20;
  const hi = Math.max(...paces) + 20;
  // Faster on top: the y scale is inverted on purpose.
  const y = scale(lo, hi, height - MARGIN.bottom, MARGIN.top);
  const x = scale(
    0,
    Math.max(points.length - 1, 1),
    MARGIN.left,
    width - MARGIN.right,
  );

  // A month is named only where the names have room. The latest always is.
  const every = Math.ceil(
    (44 * (points.length - 1)) / (width - MARGIN.left - MARGIN.right),
  );
  const named = (i: number) =>
    points.length === 1 || (points.length - 1 - i) % every === 0;

  const path = points
    .map(
      (p, i) =>
        `${i === 0 ? "M" : "L"}${x(i).toFixed(1)} ${y(p.medianSecPerKm).toFixed(
          1,
        )}`,
    )
    .join(" ");

  return (
    <svg
      ref={chart}
      viewBox={`0 0 ${width} ${height}`}
      width="100%"
      role="img"
      aria-label="Monthly median heart-rate-normalized pace, faster on top"
    >
      <Axis
        color={palette.text.secondary}
        position={MARGIN.left - 8}
        ticks={[lo + 10, (lo + hi) / 2, hi - 10].map((v) => ({
          at: y(v),
          label: formatPace(v),
        }))}
      />
      <path
        d={path}
        fill="none"
        stroke={palette.primary.main}
        strokeWidth={2}
      />
      {points.map((p, i) => (
        <g key={p.month}>
          <circle
            cx={x(i)}
            cy={y(p.medianSecPerKm)}
            r={4}
            fill={palette.primary.main}
          >
            <title>
              {`${p.month}: ${formatPace(
                p.medianSecPerKm,
              )} median of ${p.runs} runs`}
            </title>
          </circle>
          {named(i) && (
            <text
              x={x(i)}
              y={height - 12}
              textAnchor="middle"
              fontSize={12}
              fill={palette.text.secondary}
            >
              {p.month.slice(2)}
            </text>
          )}
        </g>
      ))}
      <HoverReadout
        width={width}
        left={MARGIN.left}
        top={MARGIN.top}
        right={width - MARGIN.right}
        bottom={height - MARGIN.bottom}
        points={points.map((p, i) => ({
          x: x(i),
          y: y(p.medianSecPerKm),
          lines: [
            p.month,
            formatPace(p.medianSecPerKm),
            `median of ${p.runs} runs`,
          ],
        }))}
      />
    </svg>
  );
}

export function VolumeChart({ weeks }: { weeks: WeekVolume[] }) {
  const theme = useTheme();
  const [chart, width] = useWidth();
  const height = heightFor(width, ...HEIGHTS);
  // The variables follow the scheme on the page. theme.palette does not.
  const { palette } = theme.vars ?? theme;
  if (weeks.length === 0) {
    return null;
  }

  const shown = weeks.slice(-26);
  const top = Math.max(1, ...shown.map((w) => w.minutes));
  const y = scale(0, top, height - MARGIN.bottom, MARGIN.top);
  const band = (width - MARGIN.left - MARGIN.right) / shown.length;

  return (
    <svg
      ref={chart}
      viewBox={`0 0 ${width} ${height}`}
      width="100%"
      role="img"
      aria-label="Weekly endurance minutes"
    >
      <Axis
        color={palette.text.secondary}
        position={MARGIN.left - 8}
        ticks={[0, top / 2, top].map((v) => ({
          at: y(v),
          label: `${Math.round(v)}m`,
        }))}
      />
      <Axis
        x
        color={palette.text.secondary}
        position={height - MARGIN.bottom + 18}
        ticks={[...new Set([0, shown.length - 1])].map((i) => ({
          at: i === 0 ? MARGIN.left : width - MARGIN.right,
          label: shown[i].weekStart.slice(5),
          anchor: i === 0 ? "start" : "end",
        }))}
      />
      {shown.map((week, i) => (
        <rect
          key={week.weekStart}
          x={MARGIN.left + i * band + 1}
          y={y(week.minutes)}
          width={Math.max(band - 2, 1)}
          height={y(0) - y(week.minutes)}
          rx={2}
          fill={palette.primary.main}
        >
          <title>
            {`Week of ${week.weekStart}: ${Math.round(week.minutes)} min`}
          </title>
        </rect>
      ))}
      <HoverReadout
        width={width}
        left={MARGIN.left}
        top={MARGIN.top}
        right={width - MARGIN.right}
        bottom={height - MARGIN.bottom}
        points={shown.map((week, i) => ({
          x: MARGIN.left + (i + 0.5) * band,
          y: y(week.minutes),
          lines: [
            `Week of ${week.weekStart}`,
            `${Math.round(week.minutes)} min`,
          ],
        }))}
      />
    </svg>
  );
}

/** The sum of each window of `size` days ending on that day; null until a full window exists. */
export function rollingSums(
  days: DayVolume[],
  size: number,
): (number | null)[] {
  let sum = 0;
  return days.map((day, i) => {
    sum += day.minutes;
    if (i >= size) sum -= days[i - size].minutes;
    return i >= size - 1 ? sum : null;
  });
}

/**
 * Rolling endurance minutes: each day's last seven days, and the last 28
 * days as a weekly average. No calendar edge, so the line does not drop
 * every Monday.
 */
export function RollingVolumeChart({ days }: { days: DayVolume[] }) {
  const theme = useTheme();
  const [chart, width] = useWidth();
  const height = heightFor(width, ...HEIGHTS);
  // The variables follow the scheme on the page. theme.palette does not.
  const { palette } = theme.vars ?? theme;
  if (days.length < 7) {
    return null;
  }

  const seven = rollingSums(days, 7);
  const month = rollingSums(days, 28).map((v) => (v === null ? null : v / 4));
  const values = [...seven, ...month].filter((v): v is number => v !== null);
  const top = Math.max(1, ...values);
  // The word that names the line sits over the plot.
  const head = MARGIN.top + 14;
  const y = scale(0, top, height - MARGIN.bottom, head);
  const x = scale(0, days.length - 1, MARGIN.left, width - MARGIN.right);

  const path = (series: (number | null)[]) =>
    series
      .map((v, i) => (v === null ? null : `${x(i)},${y(v)}`))
      .filter((p): p is string => p !== null)
      .map((p, i) => `${i === 0 ? "M" : "L"}${p}`)
      .join(" ");

  const last = days.length - 1;
  return (
    <svg
      ref={chart}
      viewBox={`0 0 ${width} ${height}`}
      width="100%"
      role="img"
      aria-label="Rolling seven-day and 28-day endurance minutes"
    >
      <Axis
        color={palette.text.secondary}
        position={MARGIN.left - 8}
        ticks={[0, top / 2, top].map((v) => ({
          at: y(v),
          label: `${Math.round(v)}m`,
        }))}
      />
      <Axis
        x
        color={palette.text.secondary}
        position={height - MARGIN.bottom + 18}
        ticks={[0, last].map((i) => ({
          at: x(i),
          label: days[i].date.slice(5),
          anchor: i === 0 ? "start" : "end",
        }))}
      />
      <path
        d={path(seven)}
        fill="none"
        // The line takes the shade of the "7 d" word that names it.
        stroke={palette.accentText.primary}
        strokeWidth={2}
      />
      <path
        d={path(month)}
        fill="none"
        stroke={palette.text.secondary}
        strokeWidth={2}
        strokeDasharray="2 3"
      />
      {seven[last] !== null && (
        <AccentWord
          accent="primary"
          x={width - MARGIN.right}
          y={14}
          textAnchor="end"
          fontSize={12}
        >
          7 d {Math.round(seven[last] ?? 0)}m
        </AccentWord>
      )}
      <HoverReadout
        width={width}
        left={MARGIN.left}
        top={head}
        right={width - MARGIN.right}
        bottom={height - MARGIN.bottom}
        points={days.map((d, i) => ({
          x: x(i),
          y: seven[i] === null ? undefined : y(seven[i] ?? 0),
          lines: [
            d.date,
            seven[i] === null
              ? "last 7 days: too few days yet"
              : `last 7 days: ${Math.round(seven[i] ?? 0)} min`,
            month[i] === null
              ? "28-day average: too few days yet"
              : `28-day weekly average: ${Math.round(month[i] ?? 0)} min`,
          ],
        }))}
      />
    </svg>
  );
}

export interface GoalLine {
  vdot: number;
  label: string;
}

export function ProjectionChart({
  curve,
  goals,
  engineVdot,
  reclaimVdot = null,
}: {
  curve: ProjectionPoint[];
  goals: GoalLine[];
  engineVdot: number | null;
  reclaimVdot?: number | null;
}) {
  const theme = useTheme();
  const [chart, width] = useWidth();
  const height = heightFor(width, ...HEIGHTS);
  // The variables follow the scheme on the page. theme.palette does not.
  const { palette } = theme.vars ?? theme;
  if (curve.length === 0) {
    return null;
  }

  const values = curve
    .flatMap((p) => [p.vdot, p.low, p.high])
    .concat(goals.map((g) => g.vdot))
    .concat(reclaimVdot === null ? [] : [reclaimVdot]);
  const lo = Math.min(...values) - 1.5;
  const hi = Math.max(...values) + 1.5;
  const y = scale(lo, hi, height - MARGIN.bottom, MARGIN.top);
  const months = curve[curve.length - 1].months;
  const x = scale(0, months, MARGIN.left, width - MARGIN.right);

  const path = curve
    .map(
      (p, i) =>
        `${i === 0 ? "M" : "L"}${x(p.months).toFixed(1)} ${y(p.vdot).toFixed(
          1,
        )}`,
    )
    .join(" ");

  // The band is the same curve out along its high edge and back along its low
  // one, closed: a projection without it is a guess drawn as a fact.
  const band = [
    ...curve.map(
      (p, i) =>
        `${i === 0 ? "M" : "L"}${x(p.months).toFixed(1)} ${y(p.high).toFixed(1)}`,
    ),
    ...curve
      .slice()
      .reverse()
      .map((p) => `L${x(p.months).toFixed(1)} ${y(p.low).toFixed(1)}`),
    "Z",
  ].join(" ");

  return (
    <svg
      ref={chart}
      viewBox={`0 0 ${width} ${height}`}
      width="100%"
      role="img"
      aria-label="Projected VDOT over the coming months, with its confidence band, against goal thresholds"
    >
      <path d={band} fill={palette.primary.main} opacity={0.16} />
      <Axis
        color={palette.text.secondary}
        position={MARGIN.left - 8}
        ticks={[lo + 1.5, (lo + hi) / 2, hi - 1.5].map((v) => ({
          at: y(v),
          label: v.toFixed(0),
        }))}
      />
      <Axis
        x
        color={palette.text.secondary}
        position={height - 10}
        ticks={[0, 6, 12, 18, 24, 30]
          .filter((m) => m <= months && m % (x(6) - x(0) < 48 ? 12 : 6) === 0)
          .map((m) => ({ at: x(m), label: `+${m}mo` }))}
      />
      {engineVdot !== null && engineVdot > lo && engineVdot < hi && (
        <g>
          <line
            x1={MARGIN.left}
            x2={width - MARGIN.right}
            y1={y(engineVdot)}
            y2={y(engineVdot)}
            stroke={palette.text.disabled}
            strokeDasharray="2 4"
          />
          <text
            x={width - MARGIN.right}
            y={y(engineVdot) - 5}
            textAnchor="end"
            fontSize={12}
            fill={palette.text.secondary}
          >
            engine {engineVdot.toFixed(0)}
          </text>
        </g>
      )}
      {reclaimVdot !== null && reclaimVdot > lo && reclaimVdot < hi && (
        <g>
          <line
            x1={MARGIN.left}
            x2={width - MARGIN.right}
            y1={y(reclaimVdot)}
            y2={y(reclaimVdot)}
            // The line takes its word's shade.
            stroke={palette.accentText.success}
            strokeDasharray="8 4"
          />
          <AccentWord
            accent="success"
            x={MARGIN.left + 4}
            y={y(reclaimVdot) - 5}
            fontSize={12}
          >
            past peak {reclaimVdot.toFixed(1)}
          </AccentWord>
        </g>
      )}
      {goals.map((goal) => (
        <g key={goal.label}>
          <line
            x1={MARGIN.left}
            x2={width - MARGIN.right}
            y1={y(goal.vdot)}
            y2={y(goal.vdot)}
            stroke={palette.accentText.warning}
            strokeDasharray="5 4"
          />
          <AccentWord
            accent="warning"
            x={MARGIN.left + 4}
            y={y(goal.vdot) - 5}
            fontSize={12}
          >
            {goal.label}
          </AccentWord>
        </g>
      ))}
      <path
        d={path}
        fill="none"
        stroke={palette.primary.main}
        strokeWidth={2.5}
      />
      <HoverReadout
        width={width}
        left={MARGIN.left}
        top={MARGIN.top}
        right={width - MARGIN.right}
        bottom={height - MARGIN.bottom}
        points={curve.map((p) => ({
          x: x(p.months),
          y: y(p.vdot),
          lines: [
            monthsFromNow(p.months),
            `VDOT ${p.vdot.toFixed(1)}`,
            `80% range: ${p.low.toFixed(1)} to ${p.high.toFixed(1)}`,
          ],
        }))}
      />
    </svg>
  );
}
