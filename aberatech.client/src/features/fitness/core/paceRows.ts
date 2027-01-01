import type { Summary, TrainingPace } from "./api";

/** One of Daniels' pace bands, as the server sends it. */
export interface BandRow extends TrainingPace {
  kind: "band";
}

/** His logged lactate threshold pace: one pace from his own test. */
export interface LactateRow {
  kind: "lactate";
  zone: "LT";
  name: "Lactate threshold";
  secPerKm: number;
  /** Where it falls against his T band, or null when no T band is sent. */
  againstThreshold: string | null;
}

export type PaceRow = BandRow | LactateRow;

/**
 * The one order of the pace rows, on every tab that lists them. The bands run
 * from slowest to fastest as Daniels names them, with Mod after Easy. LT
 * follows T, the band it is read against. The place is fixed. The bands
 * overlap, and a logged pace can be slower than T, inside it, or faster, so
 * an order by pace would move the row from test to test.
 */
const ORDER = ["E", "Mod", "M", "T", "LT", "I", "R"];

/** A zone's place in the order. One with no place sorts after the rest. */
const place = (zone: string) => {
  const at = ORDER.indexOf(zone);
  return at === -1 ? ORDER.length : at;
};

/** "6 s per km slower than your T band", or "inside your T band". */
function againstBand(secPerKm: number, band: TrainingPace): string {
  if (secPerKm > band.slowSecPerKm) {
    return `${Math.round(secPerKm - band.slowSecPerKm)} s per km slower than your T band`;
  }
  if (secPerKm < band.fastSecPerKm) {
    return `${Math.round(band.fastSecPerKm - secPerKm)} s per km faster than your T band`;
  }
  return "inside your T band";
}

/**
 * The rows of a list of his training paces, in order: each band the server
 * sends, and the lactate threshold pace he logged when there is one. Empty
 * when no band is sent, since the LT pace is read against the bands.
 */
export function paceRows(
  summary: Pick<Summary, "trainingPaces" | "settings">,
): PaceRow[] {
  const rows: PaceRow[] = summary.trainingPaces.map((pace) => ({
    kind: "band",
    ...pace,
  }));
  const logged = summary.settings.ltSecondsPerKm;
  if (rows.length > 0 && logged != null) {
    const threshold = bandRow(rows, "T");
    rows.push({
      kind: "lactate",
      zone: "LT",
      name: "Lactate threshold",
      secPerKm: logged,
      againstThreshold: threshold ? againstBand(logged, threshold) : null,
    });
  }
  // The sort is stable, so zones with no place keep the server's order.
  return rows.sort((a, b) => place(a.zone) - place(b.zone));
}

/**
 * The two ends of a band in the order every list prints them: the faster end
 * first. Daniels prints a band that way, "7:27-8:14" per km for Easy at VDOT
 * 30 (Daniels' Running Formula, 4th edition, Table 5.2, page 80). A pace
 * range and its speed range both come from this pair, so the two read in one
 * direction.
 */
export function bandEnds(band: TrainingPace): [number, number] {
  return [band.fastSecPerKm, band.slowSecPerKm];
}

/**
 * A row's pace as text, each end written by one format: "4:50 to 5:10" for a
 * band and "4:44" for the logged pace. Both tabs write min per km and km/h
 * through this, so no list holds an order of its own.
 */
export function paceText(
  row: PaceRow,
  format: (secPerKm: number) => string,
): string {
  const ends = row.kind === "lactate" ? [row.secPerKm] : bandEnds(row);
  return ends.map((end) => format(end)).join(" to ");
}

/**
 * A row's treadmill speed, faster end first: "10.1 to 8.6". A band's two
 * speeds are the server's, the ones a planned step of that pace carries, so a
 * list of paces and the plan's week print one number. The logged pace is no
 * band, and `belt` converts it.
 */
export function speedText(
  row: PaceRow,
  belt: (secPerKm: number) => string,
): string {
  return row.kind === "lactate"
    ? belt(row.secPerKm)
    : `${row.kmhHigh.toFixed(1)} to ${row.kmhLow.toFixed(1)}`;
}

/** The band of one zone among the rows. */
export function bandRow(rows: PaceRow[], zone: string): BandRow | undefined {
  const row = rows.find((r) => r.kind === "band" && r.zone === zone);
  return row?.kind === "band" ? row : undefined;
}

/** The logged lactate threshold row, when the rows hold one. */
export function lactateRow(rows: PaceRow[]): LactateRow | undefined {
  const row = rows.find((r) => r.kind === "lactate");
  return row?.kind === "lactate" ? row : undefined;
}
