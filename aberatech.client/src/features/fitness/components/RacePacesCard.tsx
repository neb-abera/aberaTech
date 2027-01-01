import Alert from "@mui/material/Alert";
import Box from "@mui/material/Box";
import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
import CircularProgress from "@mui/material/CircularProgress";
import Link from "@mui/material/Link";
import Table from "@mui/material/Table";
import TableBody from "@mui/material/TableBody";
import TableCell from "@mui/material/TableCell";
import TableHead from "@mui/material/TableHead";
import TableRow from "@mui/material/TableRow";
import Typography from "@mui/material/Typography";
import * as React from "react";
import { Link as RouterLink, useInRouterContext } from "react-router";
import type { AnchorInfo, Summary } from "../core/api";
import { formatPace, formatSeconds } from "../core/format";
import { lactateRow, paceRows } from "../core/paceRows";
import {
  fetchRacePaces,
  type RaceHeartRate,
  type RacePaces,
} from "../core/racePaces";
import Heading, { pinned } from "./ColumnHeading";
import MathPanel from "./MathPanel";
import { useInPart } from "./Part";

/** The table's columns, in the order they are drawn. */
export const RACE_PACE_COLUMNS = [
  "Distance",
  "Time",
  "Per km",
  "km/h",
  "Heart rate, bpm",
  "% of VO2max",
  "Nearest training pace",
] as const;

type Column = (typeof RACE_PACE_COLUMNS)[number];

/** Where the Thresholds card is: the Data tab, with its section open. */
const THRESHOLDS_LINK = "/fitness?tab=data&open=thresholds";

/**
 * The width of a Distance label. It is stated, so every other cell can be
 * held to the room beside the pinned column.
 */
const LABEL_WIDTH = "6rem";

/** A cell of the pinned Distance column: its label at the stated width. */
function Label({ children }: { children: React.ReactNode }) {
  return <Box sx={{ width: LABEL_WIDTH }}>{children}</Box>;
}

/**
 * A cell's content, held to the room beside the pinned Distance column. On
 * a desktop that is the whole text on one line. On a phone a long cell
 * wraps, so a swipe brings all of it into view next to its distance.
 * 100cqi is the width of the table's scroll box, and each of the two cells
 * has a padding on both sides.
 */
function Beside({ children }: { children: React.ReactNode }) {
  return (
    <Box
      sx={{
        width: "max-content",
        maxWidth: `calc(100cqi - ${LABEL_WIDTH} - 4 * var(--cell-pad))`,
      }}
    >
      {children}
    </Box>
  );
}

/** A column's heading. The belt speed names the incline it was worked at. */
function headingOf(column: Column, incline: string): string {
  return column === "km/h" ? `km/h at ${incline}%` : column;
}

/** "2026-05-12" as "May 12, 2026". */
function shortDate(iso: string): string {
  const [y, m, d] = iso.split("-").map(Number);
  return new Date(Date.UTC(y, m - 1, d)).toLocaleDateString("en-US", {
    day: "numeric",
    month: "short",
    year: "numeric",
    timeZone: "UTC",
  });
}

/**
 * A race's name without its detail: the part before the first comma or
 * bracket. A test logged by hand carries its course and its watch readings
 * in the name, and the Tests list shows those in full.
 */
function shortName(name: string | null): string {
  return name?.split(/[,(]/)[0].trim() || "race";
}

/** Where the VDOT came from, to finish "at VDOT 50.0 ...". */
function basisOf(anchor: AnchorInfo | null | undefined): string {
  const when = anchor?.on ? ` on ${shortDate(anchor.on)}` : "";
  switch (anchor?.kind) {
    case "Recording":
    case "Entered":
      return `from the ${shortName(anchor.name)}${when}`;
    case "Aft2Mile":
      return `from the Army Fitness Test (AFT) 2-mile${when}, which sets a floor`;
    case "TypedVdot":
      return "typed into the profile";
    default:
      return "from the profile's starting value";
  }
}

/** One race's heart rate in words, or null when there is none to show. */
function heartRateText(heartRate: RaceHeartRate | null): string | null {
  if (!heartRate || heartRate.average === null) return null;
  const { kind, average, peak } = heartRate;
  if (kind === "above") {
    return `above ${average}${peak === null ? "" : `, near ${peak} at the finish`} est.`;
  }
  const range = peak === null ? `${average}` : `${average} → ${peak}`;
  return `${range} ${kind === "measured" ? "measured" : "est."}`;
}

function meaningsOf(
  answer: RacePaces,
  incline: string,
): Record<Column, string> {
  const vdot = answer.vdot.toFixed(1);
  return {
    Distance:
      "The race distance. ‡ marks the marathon, which assumes marathon training.",
    Time: `The whole race, run fresh and all out, at VDOT ${vdot}. It comes from Daniels' VDOT formula, the same one the Pace calculator uses.`,
    "Per km": "The even pace per kilometer that runs the race in that time.",
    "km/h": `The treadmill speed at ${incline}% incline that costs the same as the flat pace, by the ACSM running equation. The incline is the one saved on the Data tab, and 1% when none is saved.`,
    "Heart rate, bpm":
      "The race average, then the peak at the finish. An est. value is worked from your max heart rate by the line Esteve-Lanao and colleagues fitted to trained men in races of 5 km to the marathon, with the peak from the same paper. Under 5 km the line is this site's extension. A race under 10 minutes ends before heart rate settles, so it reads above the last settled race's average. A measured value is what the watch recorded in the race your VDOT comes from.",
    "% of VO2max":
      "The share of VO2max a race of that length is run at, from Daniels' curve. It reaches 100% in a race of about 11 minutes.",
    "Nearest training pace":
      "Where the race pace sits against your training paces: E, Mod, M, T, I, and R from Daniels, and your logged lactate threshold (LT) pace.",
  };
}

/**
 * The thresholds line under the table. The lactate threshold pace is the row
 * paceRows gives every list of his paces.
 */
function thresholdsText(answer: RacePaces, summary: Summary): string {
  const logged = lactateRow(paceRows(summary));
  const pace = logged ? formatPace(logged.secPerKm) : null;
  const lt =
    pace !== null && answer.ltHr !== null
      ? `lactate threshold ${pace} at ${answer.ltHr} bpm`
      : pace !== null
        ? `lactate threshold ${pace}, with no heart rate logged`
        : answer.ltHr !== null
          ? `lactate threshold ${answer.ltHr} bpm, with no pace logged`
          : "no lactate threshold is logged";
  return `Your thresholds: ${lt}. Aerobic threshold ${answer.aetHr} bpm.`;
}

/**
 * What to hold in a race at each distance: time, pace, treadmill speed,
 * heart rate, share of VO2max, and the nearest training pace. Nothing is
 * typed here. The server works it from the VDOT, the incline, and the
 * thresholds on file (Neb, 2026-12-31).
 */
export default function RacePacesCard({ summary }: { summary: Summary }) {
  const inPart = useInPart();
  const routed = useInRouterContext();
  const [answer, setAnswer] = React.useState<RacePaces | null>(null);
  const [failure, setFailure] = React.useState<string | null>(null);
  /** Whether the table is scrolled sideways. */
  const [scrolled, setScrolled] = React.useState(false);

  React.useEffect(() => {
    const controller = new AbortController();
    fetchRacePaces(controller.signal)
      .then(setAnswer)
      .catch((error: unknown) => {
        if (controller.signal.aborted) return;
        setFailure(
          error instanceof Error && error.message
            ? error.message
            : "The race paces could not be loaded.",
        );
      });
    return () => controller.abort();
  }, []);

  const incline = answer
    ? String(Number(answer.inclinePercent.toFixed(1)))
    : "";
  const meanings = answer ? meaningsOf(answer, incline) : null;
  const max = answer?.maxHeartRate ?? null;

  return (
    <Card
      variant="outlined"
      component="section"
      aria-label={inPart ? undefined : "Race paces"}
    >
      <CardContent>
        {!inPart && <Typography variant="h6">Race paces</Typography>}
        {failure !== null && <Alert severity="error">{failure}</Alert>}
        {failure === null && answer === null && (
          <CircularProgress size={28} aria-label="Loading the race paces" />
        )}
        {answer !== null && meanings !== null && (
          <>
            <Typography variant="body2" sx={{ color: "text.secondary", mb: 1 }}>
              What to hold in a race at each distance, run fresh and all out, at
              VDOT {answer.vdot.toFixed(1)} {basisOf(summary.anchor)}. The km/h
              is the treadmill speed at {incline}% incline that costs the same
              as the flat pace.
              {max !== null &&
                ` Heart rate is the race average, then the peak at the finish, from a max of ${max.value} bpm (${[
                  max.source ?? "entered",
                  ...(max.measuredOn ? [shortDate(max.measuredOn)] : []),
                ].join(", ")}). It settles near the average within 10 minutes.`}
            </Typography>
            {max === null && (
              <Typography
                variant="body2"
                sx={{ color: "text.secondary", mb: 1 }}
              >
                No max heart rate is logged, so no race&apos;s heart rate is
                estimated. Log one on the{" "}
                {routed ? (
                  <Link component={RouterLink} to={THRESHOLDS_LINK}>
                    Thresholds
                  </Link>
                ) : (
                  <Link href={THRESHOLDS_LINK}>Thresholds</Link>
                )}{" "}
                card of the Data tab.
              </Typography>
            )}

            <Box
              // A container, so a cell can be sized against this box.
              sx={{ overflowX: "auto", containerType: "inline-size" }}
              onScroll={(e) => setScrolled(e.currentTarget.scrollLeft > 0)}
            >
              <Table
                size="small"
                aria-label="Race paces"
                // A narrow screen scrolls, with less padding between columns.
                sx={{
                  "--cell-pad": "16px",
                  "@container (max-width: 30rem)": { "--cell-pad": "8px" },
                  "& th, & td": { paddingInline: "var(--cell-pad)" },
                }}
              >
                <TableHead>
                  <TableRow>
                    {RACE_PACE_COLUMNS.map((column) => {
                      const first = column === "Distance";
                      const Fit = first ? Label : Beside;
                      return (
                        <TableCell
                          key={column}
                          sx={first ? pinned(scrolled) : undefined}
                        >
                          <Fit>
                            <Heading
                              column={headingOf(column, incline)}
                              meaning={meanings[column]}
                            />
                          </Fit>
                        </TableCell>
                      );
                    })}
                  </TableRow>
                </TableHead>
                <TableBody>
                  {answer.rows.map((row) => {
                    const heartRate = heartRateText(row.heartRate);
                    return (
                      <TableRow key={row.label}>
                        <TableCell sx={pinned(scrolled)}>
                          <Label>
                            {row.label}
                            {row.marathon ? " ‡" : ""}
                          </Label>
                        </TableCell>
                        <TableCell>
                          <Beside>
                            <strong>{formatSeconds(row.seconds)}</strong>
                          </Beside>
                        </TableCell>
                        <TableCell>
                          <Beside>{formatSeconds(row.secPerKm)}</Beside>
                        </TableCell>
                        <TableCell>
                          <Beside>{row.beltKmh.toFixed(1)}</Beside>
                        </TableCell>
                        <TableCell
                          sx={
                            heartRate === null
                              ? { color: "text.secondary" }
                              : undefined
                          }
                          aria-label={
                            heartRate === null ? "no value" : undefined
                          }
                        >
                          <Beside>{heartRate ?? "-"}</Beside>
                        </TableCell>
                        <TableCell>
                          <Beside>{Math.round(row.percentVo2Max)}%</Beside>
                        </TableCell>
                        <TableCell>
                          <Beside>
                            <strong>{row.nearest.zone}</strong>{" "}
                            {row.nearest.gap}
                          </Beside>
                        </TableCell>
                      </TableRow>
                    );
                  })}
                </TableBody>
              </Table>
            </Box>

            <Typography variant="body2" sx={{ mt: 1.5 }}>
              {thresholdsText(answer, summary)}
            </Typography>
            <Typography variant="body2" sx={{ color: "text.secondary" }}>
              ‡ The marathon row assumes marathon training. It is an equivalent,
              and it is no race plan at your current weekly distance.
            </Typography>

            <MathPanel steps={answer.steps} />

            {answer.sources.length > 0 && (
              <Box sx={{ mt: 3 }}>
                <Typography variant="subtitle1">Sources</Typography>
                <Box component="ul" sx={{ mt: 0.5, mb: 0, pl: 3 }}>
                  {answer.sources.map((source) => (
                    <Typography key={source.id} component="li" variant="body2">
                      <strong>{source.id}</strong>: {source.claim}{" "}
                      {source.url ? (
                        <Link
                          href={source.url}
                          target="_blank"
                          rel="noreferrer"
                        >
                          {source.work} ({source.year})
                        </Link>
                      ) : (
                        `${source.work} (${source.year})`
                      )}
                    </Typography>
                  ))}
                </Box>
              </Box>
            )}
          </>
        )}
      </CardContent>
    </Card>
  );
}
