import { useTheme } from "@mui/material/styles";
import * as React from "react";

/** One point a reader can hover: where it sits and what it is, in units. */
export interface ReadoutPoint {
  x: number;
  y?: number;
  lines: string[];
}

/**
 * The exact values under the pointer, for a hand-rolled SVG chart. Hover or
 * touch anywhere in the plot area, and the nearest point shows its values in
 * their units. Nobody reads a number off an axis by eye. Neb, 2026-12-14.
 * A tapped value stays until a tap elsewhere or a scroll.
 *
 * On a chart that is also a control, a click sets a value and the chart can
 * be drawn again around it. `chosen` is that value's point, and the box reads
 * it from the click until the pointer moves. The chart marks that point
 * itself, so the box adds no dot there.
 */
export default function HoverReadout({
  points,
  left,
  top,
  right,
  bottom,
  width,
  axis = "x",
  chosen,
}: {
  /** Nearest along x (a time series), y (rows of bars), or both (a field). */
  axis?: "x" | "y" | "xy";
  points: ReadoutPoint[];
  chosen?: ReadoutPoint;
  left: number;
  top: number;
  right: number;
  bottom: number;
  /** The chart's viewBox width, so the box stays inside it. */
  width: number;
}) {
  const theme = useTheme();
  // The variables follow the scheme on the page. theme.palette does not.
  const { palette } = theme.vars ?? theme;
  const [index, setIndex] = React.useState<number | "chosen" | null>(null);
  const area = React.useRef<SVGRectElement>(null);
  const clicked = React.useRef({ x: Number.NaN, y: Number.NaN });
  const pressed = React.useRef<{ x: number } | null>(null);

  const open = index !== null;
  React.useEffect(() => {
    if (!open) return;
    const close = (event: PointerEvent) => {
      if (event.target !== area.current) setIndex(null);
    };
    document.addEventListener("pointerdown", close);
    return () => document.removeEventListener("pointerdown", close);
  }, [open]);

  const pick = (event: React.PointerEvent<SVGRectElement>) => {
    const svg = event.currentTarget.ownerSVGElement;
    const matrix = svg?.getScreenCTM();
    if (!svg || !matrix || points.length === 0) return;
    const inverse = matrix.inverse();
    const at = {
      x: inverse.a * event.clientX + inverse.c * event.clientY + inverse.e,
      y: inverse.b * event.clientX + inverse.d * event.clientY + inverse.f,
    };
    const distance = (p: ReadoutPoint) => {
      const dx = p.x - at.x;
      const dy = (p.y ?? at.y) - at.y;
      return axis === "x"
        ? Math.abs(dx)
        : axis === "y"
          ? Math.abs(dy)
          : dx * dx + dy * dy;
    };
    let best = 0;
    for (let i = 1; i < points.length; i++) {
      if (distance(points[i]) < distance(points[best])) best = i;
    }
    setIndex(best);
  };

  const point =
    index === null
      ? null
      : index === "chosen"
        ? (chosen ?? null)
        : points[index];
  const lineHeight = 15;
  const boxWidth = point
    ? Math.max(...point.lines.map((l) => l.length)) * 6.1 + 16
    : 0;
  const boxHeight = point ? point.lines.length * lineHeight + 10 : 0;
  // Beside the point, on the side with room. It stays on the plot, off the
  // axis words, when it is narrow enough, and always on the drawing.
  const beside = point
    ? point.x + 12 + boxWidth > right
      ? point.x - 12 - boxWidth
      : point.x + 12
    : 0;
  const fits = boxWidth <= right - left;
  const first = Math.max(1, fits ? left : 1);
  const end = Math.min(width - 1, fits ? right : width - 1);
  const boxX = Math.max(first, Math.min(beside, end - boxWidth));
  // A series puts the box at the top. A bar or a cell puts it above the
  // point, or below when there is no room above.
  const above = point?.y === undefined ? top : point.y - boxHeight - 8;
  const boxY =
    axis === "x" || point?.y === undefined
      ? top + 4
      : above >= top
        ? above
        : point.y + 10;

  return (
    <g>
      {point && (
        <g pointerEvents="none" data-testid="hover-readout">
          {axis === "x" && (
            <line
              x1={point.x}
              x2={point.x}
              y1={top}
              y2={bottom}
              stroke={palette.text.secondary}
              strokeDasharray="3 3"
            />
          )}
          {point.y !== undefined && index !== "chosen" && (
            <circle
              cx={point.x}
              cy={point.y}
              r={4.5}
              fill={palette.primary.main}
              stroke={palette.background.paper}
              strokeWidth={1.5}
            />
          )}
          <rect
            x={boxX}
            y={boxY}
            width={boxWidth}
            height={boxHeight}
            rx={4}
            fill={palette.background.paper}
            stroke={palette.divider}
          />
          {point.lines.map((line, i) => (
            <text
              key={line}
              x={boxX + 8}
              y={boxY + 18 + i * lineHeight}
              fontSize={12}
              fontWeight={i === 0 ? 600 : 400}
              fill={palette.text.primary}
            >
              {line}
            </text>
          ))}
        </g>
      )}
      {/* biome-ignore lint/a11y/noStaticElementInteractions: the button around the chart takes the click and the keys. This rectangle only notes that the box reads the value they set. */}
      <rect
        ref={area}
        x={left}
        y={top}
        width={Math.max(0, right - left)}
        height={Math.max(0, bottom - top)}
        fill="transparent"
        style={{ touchAction: "pan-y" }}
        onPointerMove={(event) => {
          // A browser sends a move when the page scrolls under a pointer that
          // is still. The chosen value stays until the pointer itself moves.
          const still =
            event.clientX === clicked.current.x &&
            event.clientY === clicked.current.y;
          if (index === "chosen" && still) return;
          // A finger that has not slid may be a tap, which sets a value.
          const from = pressed.current;
          if (from && Math.abs(event.clientX - from.x) < 10) return;
          pressed.current = null;
          pick(event);
        }}
        onPointerDown={(event) => {
          if (chosen && event.pointerType === "touch") {
            pressed.current = { x: event.clientX };
          } else {
            pick(event);
          }
        }}
        onClick={(event) => {
          if (!chosen) return;
          pressed.current = null;
          clicked.current = { x: event.clientX, y: event.clientY };
          setIndex("chosen");
        }}
        onPointerCancel={() => {
          pressed.current = null;
          setIndex(null);
        }}
        // A finger leaves the plot as it lifts, before the value can be read.
        onPointerLeave={(event) => {
          if (event.pointerType !== "touch") setIndex(null);
        }}
      />
    </g>
  );
}

/** A date months from today, as the reader would say it: "Mar 2027 (+3.0 months)". */
export function monthsFromNow(months: number, today = new Date()): string {
  const date = new Date(today.getTime() + months * 30.4375 * 86_400_000);
  const label = date.toLocaleDateString("en-US", {
    month: "short",
    year: "numeric",
  });
  return months === 0
    ? `${label} (today)`
    : `${label} (+${months.toFixed(1)} months)`;
}
