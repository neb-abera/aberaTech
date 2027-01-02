import ExpandMoreIcon from "@mui/icons-material/ExpandMoreRounded";
import Accordion from "@mui/material/Accordion";
import AccordionDetails from "@mui/material/AccordionDetails";
import AccordionSummary from "@mui/material/AccordionSummary";
import Link from "@mui/material/Link";
import Table from "@mui/material/Table";
import TableBody from "@mui/material/TableBody";
import TableCell from "@mui/material/TableCell";
import TableHead from "@mui/material/TableHead";
import TableRow from "@mui/material/TableRow";
import Typography, { keepDates } from "../../../components/Words";
import type { Step } from "../core/api";

/** The table's columns, in the order they are drawn. */
const COLUMNS = ["Step", "With your numbers", "Gives", "Source"] as const;

/**
 * Four columns where the card has room for them. In a card narrower than
 * 40rem each step keeps its four cells, in the same order, on lines of
 * their own: the step, the arithmetic, then what it gives and its source
 * with their headings in front. The size is the card's, so a narrow column
 * on a desktop reads the same way as a phone.
 */
const stepLines = {
  "@container (max-width: 40rem)": {
    "&, & tbody": { display: "block" },
    // Out of sight, and still read by a screen reader.
    "& thead": {
      position: "absolute",
      width: "1px",
      height: "1px",
      overflow: "hidden",
      clipPath: "inset(50%)",
      whiteSpace: "nowrap",
    },
    "& tbody tr": {
      display: "flex",
      flexWrap: "wrap",
      columnGap: 2,
      rowGap: 0.5,
      py: 1,
      borderBottom: 1,
      borderColor: "divider",
    },
    "& tbody tr:last-of-type": { borderBottom: 0 },
    "& tbody td": {
      minWidth: 0,
      maxWidth: "100%",
      p: 0,
      border: 0,
      overflowWrap: "anywhere",
    },
    "& tbody td:nth-of-type(-n + 2)": { flexBasis: "100%" },
    "& tbody td:nth-of-type(n + 3)::before": {
      content: 'attr(data-heading) " "',
      color: "text.secondary",
    },
  },
} as const;

/**
 * The arithmetic behind whatever is above it, with this athlete's numbers
 * substituted rather than symbols. Every result the engine produces ships one
 * of these: a model that will not show its working is a model you have to take
 * on faith, and this one is asking for training years.
 */
export default function MathPanel({
  steps,
  title = "Show the math",
}: {
  steps: Step[];
  title?: string;
}) {
  if (steps.length === 0) {
    return null;
  }

  return (
    <Accordion disableGutters variant="outlined" sx={{ mt: 1 }}>
      <AccordionSummary
        expandIcon={<ExpandMoreIcon />}
        aria-controls="maths-content"
      >
        <Typography variant="body2">{title}</Typography>
      </AccordionSummary>
      <AccordionDetails
        sx={{
          overflowX: "auto",
          containerType: "inline-size",
          position: "relative",
        }}
      >
        {/* The roles are stated, since a table drawn as blocks loses them. */}
        <Table size="small" role="table" sx={stepLines}>
          <TableHead role="rowgroup">
            <TableRow role="row">
              {COLUMNS.map((column) => (
                <TableCell key={column} role="columnheader">
                  {column}
                </TableCell>
              ))}
            </TableRow>
          </TableHead>
          <TableBody role="rowgroup">
            {steps.map((step) => (
              <TableRow key={`${step.label}|${step.expression}`} role="row">
                <TableCell role="cell">{keepDates(step.label)}</TableCell>
                <TableCell
                  role="cell"
                  sx={{ fontFamily: "monospace", fontSize: 12 }}
                >
                  {keepDates(step.expression)}
                </TableCell>
                <TableCell role="cell" data-heading={COLUMNS[2]}>
                  <strong>{keepDates(step.value)}</strong>
                </TableCell>
                <TableCell role="cell" data-heading={COLUMNS[3]}>
                  {step.citationId === null ? (
                    "n/a"
                  ) : (
                    <Link href={`#source-${step.citationId}`} underline="hover">
                      {step.citationId}
                    </Link>
                  )}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </AccordionDetails>
    </Accordion>
  );
}
