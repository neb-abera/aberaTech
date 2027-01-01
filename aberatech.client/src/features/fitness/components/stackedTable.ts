/** The gap between two cells of a stacked row. */
const GAP = "6px";
const DATE = "5rem";
const REMOVE = "2.25rem";

const column = (n: number) => `& tr > :nth-of-type(${n})`;

/**
 * A table of dated rows that fits a phone. In a card narrower than 40rem each
 * row leads with its date, its name, and its remove button. Its other columns
 * follow under their headings. The date is the first column, the remove button
 * is the last, and the box around the table sets `containerType: "inline-size"`.
 *
 * @param name The name's column, counted from 1.
 * @param lines Each line's columns, as [column, percent of the line].
 */
export function stackedTable(name: number, lines: [number, number][][]) {
  const cells = lines.flatMap((line, at) =>
    line.map(([n, percent]) => [
      column(n),
      {
        flexBasis: `calc((100% - ${line.length - 1} * ${GAP}) * ${percent / 100})`,
        order: at + 2,
      },
    ]),
  );
  return {
    "@container (max-width: 40rem)": {
      display: "block",
      "& thead, & tbody": { display: "block" },
      "& tr": {
        display: "flex",
        flexWrap: "wrap",
        alignItems: "center",
        columnGap: GAP,
        borderBottom: 1,
        borderColor: "divider",
      },
      "& th, & td": {
        flex: "0 0 auto",
        minWidth: 0,
        px: 0,
        py: 0.5,
        border: 0,
        textAlign: "left",
      },
      "& td > .MuiStack-root": { justifyContent: "flex-start" },
      [column(1)]: { flexBasis: DATE, order: 0 },
      [column(name)]: {
        flexBasis: `calc(100% - ${DATE} - ${REMOVE} - 2 * ${GAP})`,
        order: 0,
      },
      "& tr > :last-child": { flexBasis: REMOVE, order: 1 },
      ...Object.fromEntries(cells),
    },
  };
}
