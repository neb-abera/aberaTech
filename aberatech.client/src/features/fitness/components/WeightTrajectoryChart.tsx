import Box from "@mui/material/Box";
import { useTheme } from "@mui/material/styles";
import Table from "@mui/material/Table";
import TableBody from "@mui/material/TableBody";
import TableCell from "@mui/material/TableCell";
import TableHead from "@mui/material/TableHead";
import TableRow from "@mui/material/TableRow";
import * as React from "react";
import HoverReadout from "../../../components/HoverReadout";
import type { WeightPath, WeightTrajectory } from "../core/api";
import { formatKg } from "../core/format";

const HEIGHT = 300;
const MARGIN = { top: 26, right: 14, bottom: 26, left: 34 };
/** Room under the goal line for three rows of dates. */
const LABEL_ROW = 16;
const UNDER_GOAL = 3 * LABEL_ROW + 8;
const FONT = 12;
const CHARACTER = 6.6;

const MONTHS = "Jan Feb Mar Apr May Jun Jul Aug Sep Oct Nov Dec".split(" ");

/** How each path is drawn. The dash carries it where the color cannot. */
const STYLES: Record<string, { color: string; width: number; dash?: string }> =
  {
    Expected: { color: "var(--weight-expected)", width: 3 },
    Plan: { color: "var(--weight-plan)", width: 2, dash: "2 5" },
    "Scale so far": { color: "var(--weight-scale)", width: 2, dash: "10 5" },
  };
const styleOf = (path: WeightPath) => STYLES[path.name] ?? STYLES.Expected;

/** Days since 1970, so dates sit on a line. */
const dayOf = (iso: string) => Date.parse(iso) / 86_400_000;

/** "5 Mar" */
function shortDate(day: number): string {
  const date = new Date(day * 86_400_000);
  return `${date.getUTCDate()} ${MONTHS[date.getUTCMonth()]}`;
}

/** Labels under their points, inside the plot, each on the first row with room. */
export function labelRows(
  xs: number[],
  widths: number[],
  left: number,
  right: number,
): { x: number; row: number }[] {
  const ends: number[] = [];
  return xs.map((at, i) => {
    const half = widths[i] / 2;
    const x = Math.min(Math.max(at, left + half), right - half);
    let row = ends.findIndex((end) => x - half > end);
    if (row < 0) row = ends.length;
    ends[row] = x + half + 6;
    return { x, row };
  });
}

/** Whole kilograms above the goal, at most seven of them. */
export function weightTicks(goalKg: number, topKg: number): number[] {
  const step = [1, 2, 5, 10, 20].find((s) => (topKg - goalKg) / s <= 7) ?? 50;
  const ticks: number[] = [];
  for (
    let kg = Math.floor(goalKg / step) * step + step;
    kg <= topKg;
    kg += step
  ) {
    ticks.push(kg);
  }
  return ticks;
}

/**
 * The chart's last day: the end of the range, or two and a half times the
 * longest path when the range runs past that.
 */
export function lastDay(
  from: number,
  ends: number[],
  latest: number | null,
): number {
  const longest = Math.max(0, ...ends.map((end) => end - from));
  if (longest === 0) return from + 7;
  return Math.max(from + longest, Math.min(latest ?? 0, from + longest * 2.5));
}

/** The first of each month in a range, or of every nth month when there are too many. */
export function monthTicks(
  from: number,
  to: number,
  most: number,
): { day: number; label: string }[] {
  const start = new Date(from * 86_400_000);
  const firsts: { day: number; label: string }[] = [];
  for (let i = 1; ; i++) {
    const at = new Date(
      Date.UTC(start.getUTCFullYear(), start.getUTCMonth() + i, 1),
    );
    const day = at.getTime() / 86_400_000;
    if (day > to) break;
    firsts.push({ day, label: MONTHS[at.getUTCMonth()] });
  }
  const every = Math.max(1, Math.ceil(firsts.length / most));
  return firsts.filter((_, i) => i % every === 0);
}

/** The element's width in pixels, so text keeps its size on a phone. */
function useWidth(): [(node: HTMLElement | null) => void, number] {
  const [width, setWidth] = React.useState(640);
  const observer = React.useRef<ResizeObserver | null>(null);
  const ref = React.useCallback((node: HTMLElement | null) => {
    observer.current?.disconnect();
    if (!node || typeof ResizeObserver === "undefined") return;
    observer.current = new ResizeObserver(([entry]) => {
      if (entry.contentRect.width > 0) setWidth(entry.contentRect.width);
    });
    observer.current.observe(node);
  }, []);
  return [ref, width];
}

/**
 * The weigh-ins since the plan began, and the paths from the trend weight to
 * the goal: at the expected rate, the plan's, and the scale's so far. The
 * table under it is the legend and holds every number.
 */
export default function WeightTrajectoryChart({
  weight,
}: {
  weight: WeightTrajectory;
}) {
  const [ref, width] = useWidth();
  if (weight.levelOn === null || weight.levelKg === null) return null;
  return (
    <Box
      ref={ref}
      sx={(theme) => ({
        mb: 2,
        "--weight-expected": "#257de0",
        "--weight-plan": "#00b894",
        "--weight-scale": "#f47230",
        ...theme.applyStyles("dark", {
          "--weight-expected": "#338ced",
          "--weight-plan": "#00a888",
          "--weight-scale": "#e76624",
        }),
      })}
    >
      <Chart
        weight={weight}
        from={{ day: dayOf(weight.levelOn), kg: weight.levelKg }}
        width={width}
      />
      {weight.paths.length > 0 && <Rates weight={weight} />}
    </Box>
  );
}

function Chart({
  weight,
  from,
  width,
}: {
  weight: WeightTrajectory;
  from: { day: number; kg: number };
  width: number;
}) {
  const theme = useTheme();
  const { palette } = theme.vars ?? theme;
  const { goalKg, weighIns } = weight;
  const reached = weight.paths.flatMap((path) =>
    path.on === null ? [] : [{ path, on: dayOf(path.on) }],
  );
  const range = weight.paths.find((p) => p.earliest && p.latest);

  // The scale's rate may be close to none. It never stretches the chart.
  const first = Math.min(from.day, ...weighIns.map((w) => dayOf(w.date)));
  const latest = range?.latest ? dayOf(range.latest) : null;
  const last = lastDay(
    from.day,
    reached.filter((r) => r.path.name !== "Scale so far").map((r) => r.on),
    latest,
  );
  const top = Math.max(from.kg, goalKg + 1, ...weighIns.map((w) => w.kg));

  const right = width - MARGIN.right;
  const goalY = HEIGHT - MARGIN.bottom - UNDER_GOAL;
  const x = (day: number) =>
    MARGIN.left + ((day - first) / (last - first)) * (right - MARGIN.left);
  const y = (kg: number) =>
    MARGIN.top + ((top - kg) / (top - goalKg)) * (goalY - MARGIN.top);

  /** The weight on a day, on the path that reaches the goal on `on`. */
  const weightOn = (on: number, day: number) =>
    on <= day
      ? goalKg
      : from.kg - ((from.kg - goalKg) * (day - from.day)) / (on - from.day);

  const ends = reached
    .filter((r) => r.on <= last)
    .sort((a, b) => a.on - b.on)
    .map((r) => ({
      ...r,
      label: `${r.path.name.split(" ")[0]} ${shortDate(r.on)}`,
    }));
  const rows = labelRows(
    ends.map((e) => x(e.on)),
    ends.map((e) => e.label.length * CHARACTER),
    MARGIN.left,
    right,
  );

  const count = ["no paths", "one path", "two paths", "three paths"];
  return (
    <svg
      viewBox={`0 0 ${width} ${HEIGHT}`}
      width="100%"
      role="img"
      aria-label={`Weight since ${shortDate(first)}, and ${count[reached.length]} to ${formatKg(goalKg)}`}
    >
      {weightTicks(goalKg, top).map((kg) => (
        <g key={kg}>
          <line
            x1={MARGIN.left}
            x2={right}
            y1={y(kg)}
            y2={y(kg)}
            stroke={palette.divider}
          />
          <text
            x={MARGIN.left - 8}
            y={y(kg) + 4}
            textAnchor="end"
            fontSize={FONT}
            fill={palette.text.secondary}
          >
            {kg}
          </text>
        </g>
      ))}
      {monthTicks(first, last, Math.floor((right - MARGIN.left) / 48)).map(
        (tick) => (
          <text
            key={tick.day}
            x={x(tick.day)}
            y={HEIGHT - 6}
            textAnchor="middle"
            fontSize={FONT}
            fill={palette.text.secondary}
          >
            {tick.label}
          </text>
        ),
      )}
      {range?.earliest && latest !== null && (
        <path
          d={`M${x(from.day)},${y(from.kg)}L${x(dayOf(range.earliest))},${goalY}L${x(Math.min(latest, last))},${goalY}L${x(Math.min(latest, last))},${y(weightOn(latest, last))}Z`}
          fill={styleOf(range).color}
          opacity={0.16}
        />
      )}
      <line
        x1={MARGIN.left}
        x2={right}
        y1={goalY}
        y2={goalY}
        stroke={palette.text.secondary}
        strokeWidth={1.5}
        strokeDasharray="6 4"
      />
      {/* The expected path is drawn last, on top. */}
      {[...reached].reverse().map(({ path, on }) => {
        const style = styleOf(path);
        const end = Math.min(on, last);
        return (
          <line
            key={path.name}
            x1={x(from.day)}
            y1={y(from.kg)}
            x2={x(end)}
            y2={y(weightOn(on, end))}
            stroke={style.color}
            strokeWidth={style.width}
            strokeDasharray={style.dash}
            strokeLinecap="round"
          />
        );
      })}
      {ends.map((end, i) => (
        <g key={end.path.name}>
          <circle
            cx={x(end.on)}
            cy={goalY}
            r={5}
            fill={styleOf(end.path).color}
            stroke={palette.background.paper}
            strokeWidth={2}
          />
          <text
            x={rows[i].x}
            y={goalY + 19 + rows[i].row * LABEL_ROW}
            textAnchor="middle"
            fontSize={FONT}
            fill={palette.text.primary}
          >
            {end.label}
          </text>
        </g>
      ))}
      {weighIns.map((w) => (
        <circle
          key={w.date}
          data-weigh-in
          cx={x(dayOf(w.date))}
          cy={y(w.kg)}
          r={4}
          fill={palette.text.primary}
          stroke={palette.background.paper}
          strokeWidth={1.5}
        />
      ))}
      {/* The outline keeps a path from running through a label. */}
      <text
        x={MARGIN.left + 4}
        y={goalY - 7}
        fontSize={FONT}
        fill={palette.text.secondary}
        stroke={palette.background.paper}
        strokeWidth={4}
        paintOrder="stroke"
      >
        Goal {formatKg(goalKg)}
      </text>
      <text
        x={x(from.day) + 10}
        y={y(from.kg) - 12}
        fontSize={FONT}
        fontWeight={600}
        fill={palette.text.primary}
        stroke={palette.background.paper}
        strokeWidth={4}
        paintOrder="stroke"
      >
        {`Trend ${from.kg.toFixed(1)} kg on ${shortDate(from.day)}`}
      </text>
      <HoverReadout
        width={width}
        left={MARGIN.left}
        top={MARGIN.top}
        right={right}
        bottom={goalY}
        points={[
          ...weighIns.map((w) => ({
            x: x(dayOf(w.date)),
            y: y(w.kg),
            lines: [shortDate(dayOf(w.date)), `${w.kg.toFixed(1)} kg weighed`],
          })),
          ...Array.from({ length: Math.floor(last - from.day) }, (_, i) => {
            const day = from.day + i + 1;
            return {
              x: x(day),
              lines: [
                shortDate(day),
                ...weight.paths.map((p) => {
                  const kg = from.kg - (p.kgPerWeek * (i + 1)) / 7;
                  return `${p.name} ${Math.max(goalKg, kg).toFixed(1)} kg`;
                }),
              ],
            };
          }),
        ]}
      />
    </svg>
  );
}

function Rates({ weight }: { weight: WeightTrajectory }) {
  const goal = formatKg(weight.goalKg);
  return (
    <Table
      size="small"
      aria-label={`When ${goal} is reached`}
      sx={{
        "& td": { whiteSpace: "nowrap" },
        "& th, & td": { px: { xs: 0.5, sm: 2 } },
      }}
    >
      <TableHead>
        <TableRow>
          <TableCell>Rate</TableCell>
          <TableCell align="right">kg a week</TableCell>
          <TableCell align="right">{goal} on</TableCell>
        </TableRow>
      </TableHead>
      <TableBody>
        {weight.paths.map((path) => (
          <TableRow key={path.name}>
            <TableCell>
              <svg
                width={26}
                height={10}
                aria-hidden="true"
                style={{ marginRight: 8 }}
              >
                <line
                  x1={2}
                  x2={24}
                  y1={5}
                  y2={5}
                  stroke={styleOf(path).color}
                  strokeWidth={styleOf(path).width}
                  strokeDasharray={styleOf(path).dash}
                  strokeLinecap="round"
                />
              </svg>
              {path.name}
            </TableCell>
            <TableCell align="right">{path.kgPerWeek.toFixed(2)}</TableCell>
            <TableCell align="right">
              {path.on
                ? `${shortDate(dayOf(path.on))} ${path.on.slice(0, 4)}`
                : "Not reached"}
            </TableCell>
          </TableRow>
        ))}
      </TableBody>
    </Table>
  );
}
