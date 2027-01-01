import { useTheme } from "@mui/material/styles";
import * as React from "react";
import AccentWord from "../../../components/AccentWord";
import HoverReadout from "../../../components/HoverReadout";
import useHoldStill from "../../../components/useHoldStill";
import useWidth, { heightFor } from "../../../components/useWidth";
import type { FactorName, SurfaceResult } from "../core/api";
import { formatSeconds, monthsFromNow, monthsWithDate } from "../core/format";

/** Under the field sit the axis words and the color key. */
const MARGIN = { right: 12, bottom: 62, left: 70 };
/** How far along the color key each of its steps sits, from the fastest. */
const KEY = Array.from({ length: 24 }, (_, step) => step / 24);
/** The room each word at the key's ends takes. */
const KEY_WORD = 100;

/**
 * A factor's value beside an axis. The menu calls months "Date", so a tick
 * is a month of a year.
 */
function axisLabel(factor: FactorName, value: number): string {
  switch (factor) {
    case "Compliance":
      return `${Math.round(value * 100)}%`;
    case "Months":
      return monthsFromNow(value);
    case "RaceMassKg":
      return `${value.toFixed(0)} kg`;
    default:
      return `${value.toFixed(1)}h`;
  }
}

/** A factor's value in the box on the field. A date reads as the answer writes it. */
function boxValue(factor: FactorName, value: number): string {
  return factor === "Months" ? monthsWithDate(value) : axisLabel(factor, value);
}

/**
 * The isoline: every combination of the two factors that lands exactly on the
 * target, traced through the grid by marching squares.
 *
 * This is the line worth having. A single answer says "nine hours a week";
 * this says "nine hours at your current compliance, or seven if you never miss
 * a session, or eight if you also drop two kilograms". That is the trade the athlete is
 * actually making, drawn rather than described.
 */
function isoline(
  grid: number[][],
  target: number,
  x: (column: number) => number,
  y: (row: number) => number,
): string[] {
  const segments: string[] = [];
  const rows = grid.length;
  const columns = grid[0]?.length ?? 0;

  for (let row = 0; row < rows - 1; row++) {
    for (let column = 0; column < columns - 1; column++) {
      const corners = [
        { v: grid[row][column], x: column, y: row },
        { v: grid[row][column + 1], x: column + 1, y: row },
        { v: grid[row + 1][column + 1], x: column + 1, y: row + 1 },
        { v: grid[row + 1][column], x: column, y: row + 1 },
      ];

      // Where the target falls between two neighbouring corners, the crossing
      // is linearly interpolated along that edge.
      const crossings: { x: number; y: number }[] = [];
      for (let i = 0; i < 4; i++) {
        const a = corners[i];
        const b = corners[(i + 1) % 4];
        if (a.v === b.v) continue;
        const t = (target - a.v) / (b.v - a.v);
        if (t < 0 || t > 1) continue;
        crossings.push({
          x: x(a.x + (b.x - a.x) * t),
          y: y(a.y + (b.y - a.y) * t),
        });
      }

      // A target that sits on one corner crosses both of its edges at that
      // corner. That is a point, and it draws nothing.
      const drawn =
        crossings.length >= 2 &&
        (Math.abs(crossings[0].x - crossings[1].x) > 1e-9 ||
          Math.abs(crossings[0].y - crossings[1].y) > 1e-9);
      if (drawn) {
        segments.push(
          `M${crossings[0].x.toFixed(1)} ${crossings[0].y.toFixed(1)}L${crossings[1].x.toFixed(1)} ${crossings[1].y.toFixed(1)}`,
        );
      }
    }
  }

  return segments;
}

const asIs = (index: number) => index;

/** The field's time at a place between its points, in columns and rows. */
function timeAt(grid: number[][], column: number, row: number): number {
  const c = Math.min(Math.max(column, 0), grid[0].length - 1);
  const r = Math.min(Math.max(row, 0), grid.length - 1);
  const left = Math.floor(c);
  const above = Math.floor(r);
  const along = (cells: number[]) => {
    const right = Math.min(left + 1, cells.length - 1);
    return cells[left] + (cells[right] - cells[left]) * (c - left);
  };
  const upper = along(grid[above]);
  const lower = along(grid[Math.min(above + 1, grid.length - 1)]);
  return upper + (lower - upper) * (r - above);
}

/**
 * Where the target sits against the field's race times. Only "line" draws the
 * target's line and the word that names it.
 *
 * On 2026-12-31 the target was faster than every time on the field. The chart
 * drew the word "target" and its time beside no line, and the sentence over it
 * described a line.
 */
export function targetOnField(surface: SurfaceResult): {
  target:
    | "none"
    | "line"
    | "faster"
    | "slower"
    | "fastest"
    | "slowest"
    | "every";
  fastest: number;
  slowest: number;
} {
  const flat = surface.seconds.flat();
  const fastest = Math.min(...flat);
  const slowest = Math.max(...flat);
  const goal = surface.targetSeconds;
  if (goal === null || flat.length === 0) {
    return { target: "none", fastest, slowest };
  }
  if (isoline(surface.seconds, goal, asIs, asIs).length > 0) {
    return { target: "line", fastest, slowest };
  }
  if (goal < fastest) return { target: "faster", fastest, slowest };
  if (goal > slowest) return { target: "slower", fastest, slowest };
  // The target is one end of the field's times. It is reached at single
  // points, and a point draws no line.
  if (fastest === slowest) return { target: "every", fastest, slowest };
  if (goal === fastest) return { target: "fastest", fastest, slowest };
  if (goal === slowest) return { target: "slowest", fastest, slowest };
  return { target: "none", fastest, slowest };
}

/**
 * The sentence about the target, for the text over the field. It is empty
 * when no target is set, which is the case when the race time is the answer.
 */
export function fieldNote(surface: SurfaceResult | null): string {
  if (!surface || surface.targetSeconds === null) return "";
  const { target, fastest, slowest } = targetOnField(surface);
  const goal = formatSeconds(surface.targetSeconds);
  const range = `Its times run from ${formatSeconds(fastest)} to ${formatSeconds(slowest)}.`;
  // How many points of the field give the target exactly.
  const points = surface.seconds
    .flat()
    .filter((seconds) => seconds === surface.targetSeconds).length;
  switch (target) {
    case "line":
      // No color is named. The line takes the shade of the word "target",
      // and that shade differs between the light and dark schemes.
      return "The line is every combination that hits your target exactly.";
    // A time that reads the same as the target is under a second from it. The
    // range would then show the target's own time, so the gap is said.
    case "faster":
      return `No combination on this field reaches your target of ${goal}. ${formatSeconds(fastest) === goal ? "Its fastest time is less than one second slower." : range}`;
    case "slower":
      return `Every combination on this field beats your target of ${goal}. ${formatSeconds(slowest) === goal ? "Its slowest time is less than one second faster." : range}`;
    case "fastest":
      return `Your target of ${goal} is the fastest time on this field. ${points === 1 ? "One combination reaches" : `${points} separate combinations reach`} it, and a single point draws no line.`;
    case "slowest":
      return `Your target of ${goal} is the slowest time on this field. ${points === 1 ? "One combination gives" : `${points} separate combinations give`} it, and every other combination beats it.`;
    case "every":
      return `Every combination on this field gives your target of ${goal}.`;
    default:
      return "";
  }
}

/**
 * Two factors swept at once, as a field of predicted race times, with the line
 * that hits the target drawn across it and the current scenario marked.
 *
 * Clicking anywhere on the field moves both factors there, which is what turns
 * a chart into a control.
 *
 * The two labels are the names the page shows for the factors. A screen reader
 * and the hover box say those, and never the names in the code.
 */
export default function ContourPlot({
  surface,
  acrossLabel,
  downLabel,
  currentAcross,
  currentDown,
  onPick,
}: {
  surface: SurfaceResult;
  acrossLabel: string;
  downLabel: string;
  currentAcross: number;
  currentDown: number;
  onPick?: (across: number, down: number) => void;
}) {
  const theme = useTheme();
  // The variables follow the scheme on the page. theme.palette does not.
  const { palette } = theme.vars ?? theme;
  const [chart, width] = useWidth();
  const height = heightFor(width, 280, 340);
  const control = React.useRef<HTMLButtonElement>(null);
  const holdStill = useHoldStill(control);
  const { acrossValues, downValues, seconds } = surface;
  if (seconds.length === 0 || acrossValues.length === 0) {
    return null;
  }

  // The word and the label follow the line. Neither is drawn without it.
  const lined =
    surface.targetSeconds !== null && targetOnField(surface).target === "line";

  // The word "target" takes a line of its own over the field.
  const top = lined ? 24 : 6;

  const columns = acrossValues.length;
  const rows = downValues.length;
  const plotWidth = width - MARGIN.left - MARGIN.right;
  const plotHeight = height - top - MARGIN.bottom;

  const cellWidth = plotWidth / (columns - 1);
  const cellHeight = plotHeight / (rows - 1);

  const x = (column: number) => MARGIN.left + column * cellWidth;
  const y = (row: number) => top + row * cellHeight;

  const flat = seconds.flat();
  const fastest = Math.min(...flat);
  const slowest = Math.max(...flat);
  const span = slowest - fastest || 1;

  // A single-hue ramp: a faster cell holds more of the scheme's blue over
  // the card color, so it is darker on a light card and brighter on a dark
  // one. One hue keeps it readable in both schemes and avoids implying
  // categories where there is a continuum.
  const shade = (value: number) => {
    const t = 1 - (value - fastest) / span;
    return `color-mix(in srgb, ${palette.primary.main} ${(12 + t * 74).toFixed(0)}%, ${palette.background.paper})`;
  };

  // Where the plan sits on the field, in columns and rows.
  const planColumn =
    ((currentAcross - acrossValues[0]) /
      (acrossValues[columns - 1] - acrossValues[0] || 1)) *
    (columns - 1);
  const planRow =
    ((currentDown - downValues[0]) /
      (downValues[rows - 1] - downValues[0] || 1)) *
    (rows - 1);

  const pick = (event: React.MouseEvent<HTMLElement>) => {
    if (!onPick) return;
    const box = event.currentTarget.getBoundingClientRect();

    // A collapsed container (a hidden tab, a display:none ancestor) measures
    // zero, and dividing by it turns a click into NaN factors that would be
    // written straight into the scenario.
    if (box.width <= 0 || box.height <= 0) return;
    const px = ((event.clientX - box.left) / box.width) * width;
    const py = ((event.clientY - box.top) / box.height) * height;

    const across =
      acrossValues[0] +
      ((px - MARGIN.left) / plotWidth) *
        (acrossValues[columns - 1] - acrossValues[0]);
    const down =
      downValues[0] +
      ((py - top) / plotHeight) * (downValues[rows - 1] - downValues[0]);

    if (
      px < MARGIN.left ||
      px > width - MARGIN.right ||
      py < top ||
      py > height - MARGIN.bottom
    ) {
      return;
    }
    holdStill();
    onPick(across, down);
  };

  // Arrow keys nudge both factors a cell at a time, so the field is usable
  // without a pointer rather than being a picture with a mouse-only shortcut.
  const nudge = (event: React.KeyboardEvent<HTMLElement>) => {
    if (!onPick) return;
    const acrossStep =
      (acrossValues[columns - 1] - acrossValues[0]) / (columns - 1);
    const downStep = (downValues[rows - 1] - downValues[0]) / (rows - 1);

    const moves: Record<string, [number, number]> = {
      ArrowLeft: [-acrossStep, 0],
      ArrowRight: [acrossStep, 0],
      ArrowUp: [0, -downStep],
      ArrowDown: [0, downStep],
    };

    const move = moves[event.key];
    if (!move) return;
    event.preventDefault();
    holdStill();
    onPick(currentAcross + move[0], currentDown + move[1]);
  };

  const line =
    lined && surface.targetSeconds !== null
      ? isoline(seconds, surface.targetSeconds, x, y)
      : [];

  // Inside a sentence the names take no capital.
  const factors = `${acrossLabel.toLowerCase()} and ${downLabel.toLowerCase()}`;

  const readout = (
    px: number,
    py: number,
    time: number,
    across: number,
    down: number,
  ) => ({
    x: px,
    y: py,
    lines: [
      `race time ${formatSeconds(time)}`,
      `${acrossLabel}: ${boxValue(surface.across, across)}`,
      `${downLabel}: ${boxValue(surface.down, down)}`,
    ],
  });

  const ticks = [0, Math.floor((columns - 1) / 2), columns - 1];
  const downTicks = [0, Math.floor((rows - 1) / 2), rows - 1];

  const field = (
    <svg
      ref={chart}
      viewBox={`0 0 ${width} ${height}`}
      width="100%"
      role="img"
      aria-label={`Predicted race time over ${factors}${line.length > 0 ? ", with the line that hits the target" : ""}`}
      style={{ display: "block" }}
    >
      {seconds.map((row, rowIndex) =>
        row.map((value, columnIndex) =>
          rowIndex < rows - 1 && columnIndex < columns - 1 ? (
            <rect
              key={`${downValues[rowIndex]}-${acrossValues[columnIndex]}`}
              x={x(columnIndex)}
              y={y(rowIndex)}
              width={cellWidth + 0.5}
              height={cellHeight + 0.5}
              fill={shade(value)}
            />
          ) : null,
        ),
      )}

      {line.map((segment) => (
        <path
          key={segment}
          d={segment}
          // The line takes the shade of the "target" word that names it.
          stroke={palette.accentText.warning}
          strokeWidth={2.5}
          fill="none"
        />
      ))}

      <circle
        cx={x(planColumn)}
        cy={y(planRow)}
        r={6}
        fill={palette.background.paper}
        stroke={palette.text.primary}
        strokeWidth={2}
      />

      {ticks.map((column) => (
        <text
          key={`x-${column}`}
          x={x(column)}
          y={height - MARGIN.bottom + 18}
          fontSize={12}
          textAnchor={
            column === 0 ? "start" : column === columns - 1 ? "end" : "middle"
          }
          fill={palette.text.secondary}
        >
          {axisLabel(surface.across, acrossValues[column])}
        </text>
      ))}
      {downTicks.map((row) => (
        <text
          key={`y-${row}`}
          // Clear of the plan's ring, which can sit on the field's left edge.
          x={MARGIN.left - 12}
          y={y(row) + (row === 0 ? 10 : row === rows - 1 ? 0 : 4)}
          fontSize={12}
          textAnchor="end"
          fill={palette.text.secondary}
        >
          {axisLabel(surface.down, downValues[row])}
        </text>
      ))}

      {/* The field's two end times, as the ends of its color key. */}
      <text x={0} y={height - 8} fontSize={12} fill={palette.text.secondary}>
        Fastest {formatSeconds(fastest)}
      </text>
      <text
        x={width}
        y={height - 8}
        fontSize={12}
        textAnchor="end"
        fill={palette.text.secondary}
      >
        Slowest {formatSeconds(slowest)}
      </text>
      {KEY.map((share) => (
        <rect
          key={share}
          data-key="color"
          x={KEY_WORD + share * (width - 2 * KEY_WORD)}
          y={height - 18}
          width={(width - 2 * KEY_WORD) / KEY.length + 0.5}
          height={10}
          fill={shade(fastest + span * share)}
        />
      ))}
      {surface.targetSeconds !== null && line.length > 0 && (
        <AccentWord
          accent="warning"
          x={width - MARGIN.right}
          y={14}
          textAnchor="end"
          fontSize={12}
        >
          target {formatSeconds(surface.targetSeconds)}
        </AccentWord>
      )}
      <HoverReadout
        axis="xy"
        width={width}
        left={MARGIN.left}
        top={top}
        right={width - MARGIN.right}
        bottom={height - MARGIN.bottom}
        points={seconds.flatMap((row, rowIndex) =>
          row.map((value, columnIndex) =>
            readout(
              x(columnIndex),
              y(rowIndex),
              value,
              acrossValues[columnIndex],
              downValues[rowIndex],
            ),
          ),
        )}
        chosen={
          onPick &&
          readout(
            x(planColumn),
            y(planRow),
            timeAt(seconds, planColumn, planRow),
            currentAcross,
            currentDown,
          )
        }
      />
    </svg>
  );

  // A real button rather than a clickable graphic: it takes focus, it answers
  // to the keyboard, and the arrow keys move both factors a cell at a time, so
  // the field is a control for everyone rather than a picture with a
  // mouse-only shortcut bolted on.
  return onPick ? (
    <button
      ref={control}
      type="button"
      onClick={pick}
      onKeyDown={nudge}
      aria-label={`Pick a combination of ${factors}. Arrow keys move both.`}
      style={{
        display: "block",
        width: "100%",
        padding: 0,
        border: 0,
        background: "none",
        cursor: "crosshair",
      }}
    >
      {field}
    </button>
  ) : (
    field
  );
}
