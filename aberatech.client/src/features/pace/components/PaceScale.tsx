import Box from "@mui/material/Box";
import { type Theme, useTheme } from "@mui/material/styles";
import * as React from "react";
import HoverReadout from "../../../components/HoverReadout";
import {
  boltPeak,
  cars,
  clock,
  geometry,
  kmhFromSecPerKm,
  kmTicks,
  LABEL_GAP,
  MILE_M,
  midpoint,
  mileTicks,
  mph,
  type OwnMark,
  ownLabelYs,
  paces,
  records,
  runSectionTop,
  secPerKmFromKmh,
  secPerMileFromSecPerKm,
  speedLabel,
  spread,
  treadmillBand,
  treadmillLabelY,
  y,
} from "../core/scale";

const WIDTH = 730;
const HEIGHT = geometry.bottom + 24;
/** The ruler's center. */
const X = 365;
const LEFT_TEXT = 212;
const RIGHT_TEXT = 484;
const GAP = LABEL_GAP;

/**
 * Colors by job, from the site's chart palette: slot 1 for the owner,
 * slot 2 for the records, slot 3 for the cars, each stepped for the scheme.
 * CSS picks the step, from the scheme on the page. The theme object in
 * script holds the scheme the site opens in, whatever the visitor picked,
 * and on 2026-12-31 that drew white words on the light page.
 */
const c = {
  own: "var(--pace-own)",
  record: "var(--pace-record)",
  car: "var(--pace-car)",
};
const rail = "var(--pace-rail)";
const band = "var(--pace-band)";
const schemeColors = (theme: Theme) => ({
  "--pace-own": "#257de0",
  "--pace-record": "#f47230",
  "--pace-car": "#00b894",
  "--pace-rail": "#ececec",
  "--pace-band": "#cdcdcd",
  ...theme.applyStyles("dark", {
    "--pace-own": "#338ced",
    "--pace-record": "#e76624",
    "--pace-car": "#00a888",
    "--pace-rail": "#2a2f36",
    "--pace-band": "#454c55",
  }),
});

interface Callout {
  key: string;
  /** Where the dot or range sits. */
  dotY: number;
  /** The far end of a range, when the mark is one. */
  endY?: number;
  /** Where the label sits after spreading. */
  labelY: number;
  title: string;
  detail: string;
  color: string;
  side: "left" | "right";
  /** x of the leader's bend, when the label moved off its dot. */
  bendX?: number;
}

/**
 * The pace scale: faster at the top, pace per km and km/h on the left,
 * pace per mile on the right. Above the break, car speeds on a squeezed
 * section. The owner's marks are on the left, the records on the right.
 */
export default function PaceScale({ own }: { own: OwnMark[] }) {
  const theme = useTheme();
  // The variables follow the scheme on the page. theme.palette does not.
  const { palette } = theme.vars ?? theme;
  const ink = palette.text.primary;
  const muted = palette.text.secondary;
  const halo = palette.background.default;

  const callouts: Callout[] = [];

  // Records on the right, pushed apart where they crowd.
  const recordYs = spread(
    records.map((r) => y(r.kmh)),
    GAP,
  );
  let bend = RIGHT_TEXT - 16;
  records.forEach((record, i) => {
    const moved = recordYs[i] - y(record.kmh) > 0.5;
    callouts.push({
      key: record.title,
      dotY: y(record.kmh),
      labelY: recordYs[i],
      title: record.title,
      detail: record.detail,
      color: c.record,
      side: "right",
      bendX: moved ? bend : undefined,
    });
    if (moved) bend -= 7;
  });

  // Bolt's peak sits just above the 40 km/h car line on the right.
  callouts.push({
    key: "bolt-peak",
    dotY: y(boltPeak.kmh),
    labelY: y(40) - 32,
    title: boltPeak.title,
    detail: boltPeak.detail,
    color: c.record,
    side: "right",
    bendX: (X + 9 + RIGHT_TEXT - 8) / 2,
  });

  // Cars on the left, metric.
  for (const car of cars) {
    callouts.push({
      key: car.name,
      dotY: y(car.kmh),
      labelY: y(car.kmh),
      title: `${car.name} · ${car.kmh} km/h`,
      detail: `${clock(secPerKmFromKmh(car.kmh))} /km`,
      color: c.car,
      side: "left",
    });
  }

  // The owner's marks on the left, below the cars, spread apart.
  const ownYs = ownLabelYs(own);
  own.forEach((mark, i) => {
    const dotY = y(midpoint(mark));
    callouts.push({
      key: `own-${i}`,
      dotY: mark.slowKmh === undefined ? dotY : y(mark.kmh),
      endY: mark.slowKmh === undefined ? undefined : y(mark.slowKmh),
      labelY: ownYs[i],
      title: mark.title,
      detail: mark.detail,
      color: c.own,
      side: "left",
      bendX:
        Math.abs(ownYs[i] - dotY) > 0.5
          ? (LEFT_TEXT + 8 + X - 9) / 2 + 12
          : undefined,
    });
  });

  const leader = (callout: Callout) => {
    const pointY =
      callout.endY === undefined
        ? callout.dotY
        : (callout.dotY + callout.endY) / 2;
    const textEdge = callout.side === "left" ? LEFT_TEXT + 8 : RIGHT_TEXT - 8;
    const rulerEdge = callout.side === "left" ? X - 9 : X + 9;
    const bendX = callout.bendX ?? (textEdge + rulerEdge) / 2;
    return `${textEdge},${callout.labelY} ${bendX},${callout.labelY} ${bendX},${pointY} ${rulerEdge},${pointY}`;
  };

  // A halo in the page color, so a leader passing behind a label never
  // runs through its letters.
  const tickLabel = {
    paintOrder: "stroke",
    stroke: halo,
    strokeWidth: 5,
    strokeLinejoin: "round",
  } as const;

  // A label's length is known only once it is drawn. On 14 Dec 2026 a
  // label as long as "Riverside certified course, Jun 9, 2026" ran past
  // the left edge.
  // So the labels are measured after drawing, and the frame widens to hold
  // every one.
  //
  // The frame only widens, and only for a label that is outside it. A
  // widened frame draws the labels smaller, and WebKit then measures them a
  // unit or so differently. On 17 Dec 2026 a frame fitted to each new
  // measure never settled, and React stopped the page (error 185). The pad
  // is larger than that jitter, so one widening holds.
  const ref = React.useRef<SVGSVGElement>(null);
  const [frame, setFrame] = React.useState({
    left: 0,
    top: 0,
    right: WIDTH,
    bottom: HEIGHT,
  });
  React.useLayoutEffect(() => {
    const svg = ref.current;
    if (!svg) return;
    const pad = 4;
    let outside = false;
    const next = { ...frame };
    for (const text of svg.querySelectorAll("text")) {
      if (typeof text.getBBox !== "function") return;
      const box = text.getBBox();
      if (box.x < frame.left) {
        outside = true;
        next.left = Math.min(next.left, Math.floor(box.x - pad));
      }
      if (box.y < frame.top) {
        outside = true;
        next.top = Math.min(next.top, Math.floor(box.y - pad));
      }
      if (box.x + box.width > frame.right) {
        outside = true;
        next.right = Math.max(next.right, Math.ceil(box.x + box.width + pad));
      }
      if (box.y + box.height > frame.bottom) {
        outside = true;
        next.bottom = Math.max(
          next.bottom,
          Math.ceil(box.y + box.height + pad),
        );
      }
    }
    if (outside) setFrame(next);
  });
  const viewBox = `${frame.left} ${frame.top} ${frame.right - frame.left} ${frame.bottom - frame.top}`;

  return (
    <Box
      component="svg"
      sx={schemeColors}
      ref={ref}
      viewBox={viewBox}
      width="100%"
      role="img"
      aria-label="Running pace scale from 5 to 100 km/h, with pace per km, pace per mile, men's world records, car speeds and my own marks"
    >
      <text
        x={X - 25}
        y={14}
        fontSize={11}
        fontWeight={700}
        fill={ink}
        textAnchor="end"
      >
        min/km
      </text>
      <text x={X - 25} y={27} fontSize={10} fill={muted} textAnchor="end">
        km/h
      </text>
      <text x={X + 25} y={14} fontSize={11} fontWeight={700} fill={ink}>
        min/mile
      </text>

      {/* Leaders first, so the tick labels' halos sit over them. */}
      {callouts.map((callout) => (
        <polyline
          key={`leader-${callout.key}`}
          points={leader(callout)}
          fill="none"
          stroke={callout.color}
          strokeWidth={1.3}
          opacity={0.75}
        />
      ))}
      {cars.map((car) => (
        <line
          key={`mph-${car.name}`}
          x1={X + 9}
          x2={RIGHT_TEXT - 8}
          y1={y(car.kmh)}
          y2={y(car.kmh)}
          stroke={c.car}
          strokeWidth={1.3}
          opacity={0.75}
        />
      ))}

      {/* The ruler: squeezed car section, a break, then the running range. */}
      <rect
        x={X - 9}
        y={y(geometry.carTop)}
        width={18}
        height={y(geometry.carBottom) - y(geometry.carTop)}
        rx={9}
        fill={rail}
        fillOpacity={0.5}
        stroke={muted}
        strokeDasharray="3 3"
      />
      {[8, 14].map((dy) => (
        <line
          key={dy}
          x1={X - 13}
          x2={X + 13}
          y1={y(geometry.carBottom) + dy + 4}
          y2={y(geometry.carBottom) + dy - 2}
          stroke={muted}
          strokeWidth={1.5}
        />
      ))}
      <rect
        x={X - 9}
        y={runSectionTop}
        width={18}
        height={geometry.bottom - runSectionTop}
        rx={9}
        fill={rail}
      />
      <rect
        x={X - 9}
        y={y(treadmillBand.to)}
        width={18}
        height={y(treadmillBand.from) - y(treadmillBand.to)}
        fill={band}
      >
        <title>Typical gym treadmill top speed, 20 to 25 km/h</title>
      </rect>
      <path
        d={`M${X - 80},${y(treadmillBand.to)} h-6 V${y(treadmillBand.from)} h6`}
        fill="none"
        stroke={muted}
      />
      <text
        x={X - 94}
        y={treadmillLabelY - 2}
        fontSize={11}
        fill={muted}
        textAnchor="end"
      >
        Gym treadmill
      </text>
      <text
        x={X - 94}
        y={treadmillLabelY + 12}
        fontSize={11}
        fill={muted}
        textAnchor="end"
      >
        top speed
      </text>

      {kmTicks.map((tick) => {
        const kmh = kmhFromSecPerKm(tick.secPerKm);
        const ty = y(kmh);
        return (
          <g key={`km-${tick.secPerKm}`}>
            <line
              x1={X - 17}
              x2={X - 9}
              y1={ty}
              y2={ty}
              stroke={ink}
              strokeWidth={1.2}
            />
            <text
              x={X - 25}
              y={ty + 4}
              fontSize={tick.anchor ? 13 : 11.5}
              fontWeight={tick.anchor ? 700 : 400}
              fill={ink}
              textAnchor="end"
              {...tickLabel}
            >
              {clock(tick.secPerKm)}
            </text>
            <text
              x={X - 25 - (tick.anchor ? 40 : 34)}
              y={ty + 4}
              fontSize={10}
              fill={muted}
              textAnchor="end"
              {...tickLabel}
            >
              {speedLabel(kmh)}
            </text>
          </g>
        );
      })}

      {mileTicks.map((secPerMile) => {
        const ty = y(kmhFromSecPerKm((secPerMile * 1000) / MILE_M));
        return (
          <g key={`mi-${secPerMile}`}>
            <line
              x1={X + 9}
              x2={X + 17}
              y1={ty}
              y2={ty}
              stroke={ink}
              strokeWidth={1.2}
            />
            <text
              x={X + 25}
              y={ty + 4}
              fontSize={11.5}
              fill={ink}
              {...tickLabel}
            >
              {clock(secPerMile)}
            </text>
          </g>
        );
      })}

      {callouts.map((callout) => {
        const anchor = callout.side === "left" ? "end" : "start";
        const tx = callout.side === "left" ? LEFT_TEXT : RIGHT_TEXT;
        return (
          <g key={callout.key}>
            {callout.endY === undefined ? (
              <circle
                cx={X}
                cy={callout.dotY}
                r={6.5}
                fill={callout.color}
                stroke={halo}
                strokeWidth={2.5}
              />
            ) : (
              <rect
                x={X - 6}
                y={Math.min(callout.dotY, callout.endY)}
                width={12}
                height={Math.max(4, Math.abs(callout.endY - callout.dotY))}
                rx={5}
                fill={callout.color}
                stroke={halo}
                strokeWidth={2}
              />
            )}
            <text
              x={tx}
              y={callout.labelY - 2}
              fontSize={12.5}
              fontWeight={700}
              fill={ink}
              textAnchor={anchor}
            >
              {callout.title}
            </text>
            <text
              x={tx}
              y={callout.labelY + 13}
              fontSize={11}
              fill={muted}
              textAnchor={anchor}
            >
              {callout.detail}
            </text>
          </g>
        );
      })}

      {cars.map((car) => (
        <text
          key={`mph-label-${car.name}`}
          x={RIGHT_TEXT}
          y={y(car.kmh) + 4}
          fontSize={12.5}
          fill={ink}
        >
          <tspan fontWeight={700}>{Math.round(mph(car.kmh))} mph</tspan>
          <tspan fill={muted} fontSize={11}>
            {` · ${clock(secPerMileFromSecPerKm(secPerKmFromKmh(car.kmh)))} /mi`}
          </tspan>
        </text>
      ))}
      <HoverReadout
        axis="y"
        width={WIDTH}
        left={LEFT_TEXT}
        top={geometry.top}
        right={RIGHT_TEXT}
        bottom={geometry.bottom}
        points={Array.from({ length: 191 }, (_, i) => 5 + i * 0.5).map(
          (kmh) => ({
            x: X,
            y: y(kmh),
            lines: [
              `${speedLabel(kmh)} km/h (${mph(kmh).toFixed(1)} mph)`,
              paces(kmh),
            ],
          }),
        )}
      />
    </Box>
  );
}
