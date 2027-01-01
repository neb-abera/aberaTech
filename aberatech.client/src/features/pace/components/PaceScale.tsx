import Box from "@mui/material/Box";
import { type Theme, useTheme } from "@mui/material/styles";
import * as React from "react";
import HoverReadout from "../../../components/HoverReadout";
import {
  clock,
  columns,
  geometry,
  kmhFromSecPerKm,
  kmTicks,
  labelText,
  layout,
  type MarkKind,
  type Measure,
  MILE_M,
  mileTicks,
  mph,
  type OwnMark,
  paces,
  scaleMarks,
  speedLabel,
  treadmillBand,
} from "../core/scale";

/** The widest the scale draws. Past it the label column is mostly empty. */
const MAX_WIDTH = 560;
/** The width where nothing can be measured: a test without a browser. */
const UNMEASURED_WIDTH = 360;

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
  display: "block",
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

/**
 * The width of words in a font, from a canvas. Where there is no canvas, as
 * in a test without a browser, an average letter stands in.
 */
function measureIn(family: string): Measure {
  const pen =
    typeof CanvasRenderingContext2D === "undefined"
      ? null
      : document.createElement("canvas").getContext("2d");
  return (text, size, weight) => {
    if (!pen) return text.length * size * 0.55;
    pen.font = `${weight} ${size}px ${family}`;
    return pen.measureText(text).width;
  };
}

const RAIL_X = columns.rail + columns.railWidth / 2;
/**
 * A pace per mile number: its font size, the room its plate leaves beside
 * the digits, and the plate's height, all in px. The digits stand 8 px
 * tall, so the plate clears them by 2 px on every side. A plate 22 px tall
 * cut the steep leaders near the bottom of the scale into pieces 7 px long
 * on his iPhone. At 12 px a leader loses 12 px of its height at a number
 * and shows for 11 px between the two closest numbers, which are 23 px
 * apart.
 */
const MILE_TICK = { size: 11.5, pad: 2, plate: 12 } as const;
const RAIL_RIGHT = columns.rail + columns.railWidth;

/**
 * The pace scale: faster at the top, km/h and pace per km left of the rail,
 * pace per mile right of it, then every mark's label in one column. Above
 * the break, car speeds on a squeezed section.
 *
 * It is one drawing on every device, a pixel to a unit, so its words are 11
 * to 13 px on a phone and on a desktop. It takes the width it is given, up
 * to 560 px. A narrower column wraps its labels and grows taller.
 */
export default function PaceScale({ own }: { own: OwnMark[] }) {
  const theme = useTheme();
  // The variables follow the scheme on the page. theme.palette does not.
  const { palette } = theme.vars ?? theme;
  const ink = palette.text.primary;
  const muted = palette.text.secondary;
  const page = palette.background.default;
  const colorOf: Record<MarkKind, string> = {
    own: c.own,
    record: c.record,
    car: c.car,
    treadmill: muted,
  };

  // The width comes from the box around the drawing, which the drawing
  // cannot widen. So a new width never feeds back into itself.
  const box = React.useRef<HTMLDivElement>(null);
  const [room, setRoom] = React.useState<{
    width: number;
    family: string;
  } | null>(null);
  React.useLayoutEffect(() => {
    const el = box.current;
    if (!el) return;
    const read = () => {
      const width =
        Math.floor(el.getBoundingClientRect().width) || UNMEASURED_WIDTH;
      const family = getComputedStyle(el).fontFamily || "sans-serif";
      setRoom((was) =>
        was && was.width === width && was.family === family
          ? was
          : { width, family },
      );
    };
    read();
    if (typeof ResizeObserver === "undefined") return;
    const observer = new ResizeObserver(read);
    observer.observe(el);
    return () => observer.disconnect();
  }, []);

  const measure = React.useMemo(
    () => (room ? measureIn(room.family) : null),
    [room],
  );
  const plan = React.useMemo(
    () => room && measure && layout(scaleMarks(own), room.width, measure),
    [own, room, measure],
  );

  const { title, detail } = labelText;
  const y = plan?.axis.y;

  return (
    <Box ref={box} sx={{ maxWidth: MAX_WIDTH }}>
      {plan && y && measure && (
        <Box
          component="svg"
          sx={schemeColors}
          viewBox={`0 0 ${plan.width} ${plan.height}`}
          width={plan.width}
          height={plan.height}
          role="img"
          aria-label="Running pace scale from 5 to 100 km/h, with pace per km, pace per mile, men's world records, car speeds, and my own marks"
        >
          {/* The three column titles, on one line. */}
          <text x={0} y={14} fontSize={11} fill={muted}>
            km/h
          </text>
          <text
            x={columns.rail - 3}
            y={14}
            fontSize={11}
            fontWeight={700}
            fill={ink}
            textAnchor="end"
          >
            min/km
          </text>
          <text
            x={columns.mile}
            y={14}
            fontSize={11}
            fontWeight={700}
            fill={ink}
          >
            min/mile
          </text>

          {/* Leaders first, so the plates and the rail sit over them. */}
          {plan.marks.map((mark) => {
            const middle = mark.top + mark.height / 2;
            return (
              <polyline
                key={`leader-${mark.kind}-${mark.title}`}
                points={`${RAIL_RIGHT},${mark.y} ${RAIL_RIGHT + 5},${mark.y} ${columns.label - 12},${middle} ${columns.label - 7},${middle}`}
                fill="none"
                stroke={colorOf[mark.kind]}
                strokeWidth={1.3}
                opacity={0.75}
              />
            );
          })}

          {/*
            A leader crosses the pace per mile column to reach its label. A
            plate in the page color under each number keeps the line out of
            its digits.
          */}
          {mileTicks.map((secPerMile) => (
            <rect
              key={`plate-${secPerMile}`}
              data-plate
              x={columns.mile - MILE_TICK.pad}
              y={
                y(kmhFromSecPerKm((secPerMile * 1000) / MILE_M)) -
                MILE_TICK.plate / 2
              }
              width={
                measure(clock(secPerMile), MILE_TICK.size, 400) +
                2 * MILE_TICK.pad
              }
              height={MILE_TICK.plate}
              fill={page}
            />
          ))}

          {/* The rail: squeezed car section, a break, then the running range. */}
          <rect
            data-rail
            x={columns.rail}
            y={y(geometry.carTop)}
            width={columns.railWidth}
            height={y(geometry.carBottom) - y(geometry.carTop)}
            rx={8}
            fill={rail}
            fillOpacity={0.5}
            stroke={muted}
            strokeDasharray="3 3"
          />
          {[8, 14].map((dy) => (
            <line
              key={dy}
              x1={RAIL_X - 12}
              x2={RAIL_X + 12}
              y1={y(geometry.carBottom) + dy + 4}
              y2={y(geometry.carBottom) + dy - 2}
              stroke={muted}
              strokeWidth={1.5}
            />
          ))}
          <rect
            data-rail
            x={columns.rail}
            y={plan.axis.runTop}
            width={columns.railWidth}
            height={plan.axis.bottom - plan.axis.runTop}
            rx={8}
            fill={rail}
          />
          <rect
            x={columns.rail}
            y={y(treadmillBand.to)}
            width={columns.railWidth}
            height={y(treadmillBand.from) - y(treadmillBand.to)}
            fill={band}
          >
            <title>Typical gym treadmill top speed, 20 to 25 km/h</title>
          </rect>

          {kmTicks.map((tick) => {
            const kmh = kmhFromSecPerKm(tick.secPerKm);
            const ty = y(kmh);
            return (
              <g key={`km-${tick.secPerKm}`}>
                <line
                  x1={columns.rail - 6}
                  x2={columns.rail}
                  y1={ty}
                  y2={ty}
                  stroke={ink}
                  strokeWidth={1.2}
                />
                <text
                  data-tick="min/km"
                  x={columns.minKm}
                  y={ty + 4}
                  fontSize={tick.anchor ? 13 : 11.5}
                  fontWeight={tick.anchor ? 700 : 400}
                  fill={ink}
                  textAnchor="end"
                >
                  {clock(tick.secPerKm)}
                </text>
                <text
                  data-tick="km/h"
                  x={columns.kmh}
                  y={ty + 4}
                  fontSize={11}
                  fill={muted}
                  textAnchor="end"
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
                  x1={RAIL_RIGHT}
                  x2={RAIL_RIGHT + 6}
                  y1={ty}
                  y2={ty}
                  stroke={ink}
                  strokeWidth={1.2}
                />
                <text
                  data-tick="min/mile"
                  x={columns.mile}
                  y={ty + 4}
                  fontSize={MILE_TICK.size}
                  fill={ink}
                >
                  {clock(secPerMile)}
                </text>
              </g>
            );
          })}

          {plan.marks.map((mark) => {
            const color = colorOf[mark.kind];
            const firstLine = mark.top + 12;
            const detailTop =
              firstLine + mark.titleLines.length * title.line - 1.5;
            return (
              <g
                key={`mark-${mark.kind}-${mark.title}`}
                data-mark={mark.kind}
                data-title={mark.title}
              >
                {/* The treadmill's mark is its band on the rail. */}
                {mark.kind !== "treadmill" &&
                  (mark.slowKmh === undefined ? (
                    <circle
                      cx={RAIL_X}
                      cy={mark.y}
                      r={6}
                      fill={color}
                      stroke={page}
                      strokeWidth={2.5}
                    />
                  ) : (
                    <rect
                      x={RAIL_X - 5.5}
                      y={y(mark.kmh)}
                      width={11}
                      height={Math.max(4, y(mark.slowKmh) - y(mark.kmh))}
                      rx={5}
                      fill={color}
                      stroke={page}
                      strokeWidth={2}
                    />
                  ))}
                <rect
                  x={columns.label - 7}
                  y={mark.top + 1}
                  width={3}
                  height={mark.height - 2}
                  rx={1.5}
                  fill={color}
                />
                {mark.titleLines.map((line, n) => (
                  <text
                    key={line}
                    x={columns.label}
                    y={firstLine + n * title.line}
                    fontSize={title.size}
                    fontWeight={title.weight}
                    fill={ink}
                  >
                    {line}
                  </text>
                ))}
                {mark.detailLines.map((line, n) => (
                  <text
                    key={line}
                    x={columns.label}
                    y={detailTop + n * detail.line}
                    fontSize={detail.size}
                    fill={muted}
                  >
                    {line}
                  </text>
                ))}
              </g>
            );
          })}

          {/* The exact value under a pointer or a finger on the rail. */}
          <HoverReadout
            axis="y"
            width={plan.width}
            left={0}
            top={geometry.top}
            right={columns.label - 8}
            bottom={plan.axis.bottom}
            points={Array.from({ length: 191 }, (_, i) => 5 + i * 0.5).map(
              (kmh) => ({
                x: RAIL_X,
                y: y(kmh),
                lines: [
                  `${speedLabel(kmh)} km/h (${mph(kmh).toFixed(1)} mph)`,
                  paces(kmh),
                ],
              }),
            )}
          />
        </Box>
      )}
    </Box>
  );
}
