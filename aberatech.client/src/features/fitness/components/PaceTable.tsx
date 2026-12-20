import Box from "@mui/material/Box";
import Table from "@mui/material/Table";
import TableBody from "@mui/material/TableBody";
import TableCell from "@mui/material/TableCell";
import TableHead from "@mui/material/TableHead";
import TableRow from "@mui/material/TableRow";
import * as React from "react";
import { formatSeconds } from "../core/format";
import { type Cell, PACE_COLUMNS, type PaceRow } from "../core/paceTable";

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
const EMPTY = "—";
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
  "Even split": {
    value: (row) => show(row.evenSplit, formatSplit),
    strong: true,
  },
  "Whole race": {
    value: (row) => show(row.whole, formatSeconds),
    strong: true,
  },
  "Per km": { value: (row) => show(row.perKm, formatSeconds) },
  "Per mile": { value: (row) => show(row.perMile, formatSeconds) },
  "You now": { value: (row) => show(row.now, formatSeconds) },
  Gap: {
    value: (row) =>
      typeof row.whole === "number" && typeof row.now === "number"
        ? { text: gap(row.whole, row.now), empty: false }
        : show(row.now === undefined ? undefined : null, formatSeconds),
  },
  Riegel: { value: (row) => show(row.riegel, formatSeconds) },
};

/**
 * The calculator's one result table. Every input draws these columns, in
 * this order, from rows built by buildPaceTable.
 */
export default function PaceTable({ rows }: { rows: PaceRow[] }) {
  /** Whether the table is scrolled sideways. */
  const [scrolled, setScrolled] = React.useState(false);
  return (
    <Box
      sx={{ overflowX: "auto" }}
      onScroll={(e) => setScrolled(e.currentTarget.scrollLeft > 0)}
    >
      <Table
        size="small"
        aria-label="Paces"
        // A heading or a distance never wraps. A narrow screen scrolls.
        sx={{ "& th, & td": { whiteSpace: "nowrap" } }}
      >
        <TableHead>
          <TableRow>
            {PACE_COLUMNS.map((column) => (
              <TableCell
                key={column}
                sx={column === "Distance" ? pinned(scrolled) : undefined}
              >
                {column}
              </TableCell>
            ))}
          </TableRow>
        </TableHead>
        <TableBody>
          {rows.map((row) => (
            <TableRow key={row.label}>
              {PACE_COLUMNS.map((column) => {
                if (column === "Distance") {
                  return (
                    <TableCell key={column} sx={pinned(scrolled)}>
                      {row.label}
                      {row.extrapolated ? " †" : ""}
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
                    {CELLS[column].strong && !empty ? (
                      <strong>{text}</strong>
                    ) : (
                      text
                    )}
                  </TableCell>
                );
              })}
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </Box>
  );
}

/**
 * The first column stays in view while a narrow screen scrolls the table.
 * The card behind it is translucent, so the cell turns opaque only once
 * the table is scrolled and other cells pass under it.
 */
function pinned(scrolled: boolean) {
  return {
    position: "sticky",
    left: 0,
    zIndex: 1,
    bgcolor: scrolled ? "background.default" : "transparent",
  } as const;
}
