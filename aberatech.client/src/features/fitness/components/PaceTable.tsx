import Box from "@mui/material/Box";
import Checkbox from "@mui/material/Checkbox";
import FormControlLabel from "@mui/material/FormControlLabel";
import Table from "@mui/material/Table";
import TableBody from "@mui/material/TableBody";
import TableCell from "@mui/material/TableCell";
import TableHead from "@mui/material/TableHead";
import TableRow from "@mui/material/TableRow";
import * as React from "react";
import { formatSeconds } from "../core/format";
import {
  type Cell,
  PACE_COLUMNS,
  type PaceRow,
  type RaceInput,
} from "../core/paceTable";
import { Beside, cellPadding, Label, scrollBox } from "./BesideCell";
import Heading, { pinned } from "./ColumnHeading";

/**
 * A split keeps tenths, as a track watch shows it: 45.0 s, 1:11.3. Ten
 * minutes and longer read m:ss.
 */
export function formatSplit(seconds: number): string {
  const tenths = Math.round(seconds * 10);
  if (tenths < 600) return `${(tenths / 10).toFixed(1)} s`;
  if (tenths >= 6000) return formatSeconds(seconds);
  const minutes = Math.floor(tenths / 600);
  const rest = (tenths % 600) / 10;
  return `${minutes}:${rest.toFixed(1).padStart(4, "0")}`;
}

/** Whole race against now: "0:42 faster (4.1%)", or "same". */
export function gap(whatIf: number, now: number): string {
  const diff = Math.round(now - whatIf);
  if (diff === 0) return "same";
  const pct = ((Math.abs(now - whatIf) / now) * 100).toFixed(1);
  return `${formatSeconds(Math.abs(diff))} ${diff > 0 ? "faster" : "slower"} (${pct}%)`;
}

/** No value for this input. */
const EMPTY = "-";
/** The server has not answered yet. */
const PENDING = "…";

function show(
  cell: Cell,
  format: (seconds: number) => string,
): { text: string; empty: boolean } {
  if (cell === undefined) return { text: PENDING, empty: true };
  if (cell === null) return { text: EMPTY, empty: true };
  return { text: format(cell), empty: false };
}

type Column = (typeof PACE_COLUMNS)[number];

/** Each column's cell, keyed by its heading so no column can be left out. */
const CELLS: Record<
  Exclude<Column, "Distance">,
  { value: (row: PaceRow) => ReturnType<typeof show>; strong?: boolean }
> = {
  "Split in race": {
    value: (row) => show(row.evenSplit, formatSplit),
    strong: true,
  },
  "Race, Daniels": {
    value: (row) => show(row.whole, formatSeconds),
    strong: true,
  },
  "Per km": { value: (row) => show(row.perKm, formatSeconds) },
  "Per mile": { value: (row) => show(row.perMile, formatSeconds) },
  "Race, Riegel": { value: (row) => show(row.riegel, formatSeconds) },
  "Race now": { value: (row) => show(row.now, formatSeconds) },
  Gap: {
    value: (row) =>
      typeof row.whole === "number" && typeof row.now === "number"
        ? { text: gap(row.whole, row.now), empty: false }
        : show(row.now === undefined ? undefined : null, formatSeconds),
  },
};

/**
 * What each column means, in words and with this input's own 400 m row.
 * Every column of PACE_COLUMNS has an entry, so a new column cannot ship
 * without one.
 */
export function columnMeanings(input: {
  rows: PaceRow[];
  race: RaceInput | null;
  vdot: number | null;
  nowVdot: number | null;
  basis: string | null;
}): Record<Column, string> {
  const { rows, race, vdot, nowVdot, basis } = input;
  const row = rows.find((r) => r.label === "400 m");
  const at = (cell: Cell, format: (s: number) => string) =>
    typeof cell === "number" ? format(cell) : null;
  const split = row && at(row.evenSplit, formatSplit);
  const daniels = row && at(row.whole, formatSeconds);
  const riegel = row && at(row.riegel, formatSeconds);
  const now = row && at(row.now, formatSeconds);
  const fitness =
    vdot === null
      ? "the VDOT the input gives"
      : `VDOT ${vdot.toFixed(1)}${race ? `, the fitness ${race.label} shows` : basis ? `, from ${basis}` : ""}`;
  return {
    Distance:
      "The length of a piece of the race, or of a whole race. † marks under 1,500 m, where neither model was built to reach.",
    "Split in race": race
      ? `How long each piece of ${race.label} takes at one even pace: race time × piece ÷ race distance. No fitness model enters it.${split ? ` 400 m: ${split}.` : ""} Empty past the race's own distance.`
      : "How long each piece of a race takes at one even pace. Enter a race or a goal to fill it.",
    "Race, Daniels": `Your time for a whole race at this distance, run fresh and all out, at ${fitness}, by Daniels' VDOT tables.${daniels ? ` 400 m: ${daniels}.` : ""}${split && daniels ? ` A 400 m raced alone is faster than a 400 m split inside the longer race.` : ""}`,
    "Per km": "The pace of the Daniels race, per kilometer.",
    "Per mile": "The pace of the Daniels race, per mile.",
    "Race, Riegel": race
      ? `The same whole race by a second model, Riegel's: race time × (distance ÷ race distance)^1.06. It scales the race you entered and uses no VDOT.${riegel ? ` 400 m: ${riegel}.` : ""}`
      : "The same whole race by a second model, Riegel's, which scales a race you enter. Enter one to fill it.",
    "Race now": race
      ? `The Daniels race at your fitness on file${nowVdot === null ? "" : `, VDOT ${nowVdot.toFixed(1)}`}.${now ? ` 400 m: ${now}.` : ""}`
      : "The Daniels race at your fitness on file. With no race entered, Race, Daniels already is that, so this fills when you enter a race.",
    Gap: "How much faster or slower Race, Daniels is than Race now.",
  };
}

/**
 * The calculator's one result table. Every input draws these columns, in
 * this order, from rows built by buildPaceTable.
 */
export default function PaceTable({
  rows,
  meanings,
}: {
  rows: PaceRow[];
  meanings: Record<Column, string>;
}) {
  /** Whether the table is scrolled sideways. */
  const [scrolled, setScrolled] = React.useState(false);
  /** The table opens metric. Neb, 2026-12-29: miles may be an option. */
  const [miles, setMiles] = React.useState(false);
  const columns = PACE_COLUMNS.filter((c) => miles || c !== "Per mile");
  return (
    <>
      <Box
        sx={scrollBox}
        onScroll={(e) => setScrolled(e.currentTarget.scrollLeft > 0)}
      >
        <Table
          size="small"
          aria-label="Paces"
          // A heading or a distance stays on one line. A narrow screen
          // scrolls. Under 15rem the longest headings have no room for one.
          sx={[
            cellPadding,
            {
              "& th, & td:first-of-type": { whiteSpace: "nowrap" },
              "@container (max-width: 15rem)": {
                "& th:not(:first-of-type)": { whiteSpace: "normal" },
              },
            },
          ]}
        >
          <TableHead>
            <TableRow>
              {columns.map((column) => {
                const first = column === "Distance";
                const Fit = first ? Label : Beside;
                return (
                  <TableCell
                    key={column}
                    sx={first ? pinned(scrolled) : undefined}
                  >
                    <Fit>
                      <Heading column={column} meaning={meanings[column]} />
                    </Fit>
                  </TableCell>
                );
              })}
            </TableRow>
          </TableHead>
          <TableBody>
            {rows.map((row) => (
              <TableRow key={row.label}>
                {columns.map((column) => {
                  if (column === "Distance") {
                    return (
                      <TableCell key={column} sx={pinned(scrolled)}>
                        <Label>
                          {row.label}
                          {row.extrapolated ? " †" : ""}
                        </Label>
                      </TableCell>
                    );
                  }
                  const { text, empty } = CELLS[column].value(row);
                  return (
                    <TableCell
                      key={column}
                      sx={empty ? { color: "text.secondary" } : undefined}
                      aria-label={
                        text === EMPTY
                          ? "no value"
                          : text === PENDING
                            ? "calculating"
                            : undefined
                      }
                    >
                      <Beside>
                        {CELLS[column].strong && !empty ? (
                          <strong>{text}</strong>
                        ) : (
                          text
                        )}
                      </Beside>
                    </TableCell>
                  );
                })}
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </Box>
      <FormControlLabel
        control={
          <Checkbox
            size="small"
            checked={miles}
            onChange={(event) => setMiles(event.target.checked)}
          />
        }
        label="Show pace per mile too"
        slotProps={{ typography: { variant: "body2" } }}
      />
    </>
  );
}
