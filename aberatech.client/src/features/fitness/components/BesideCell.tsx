import Box from "@mui/material/Box";
import type * as React from "react";

/**
 * The width of a Distance label. It is stated, so every other cell can be
 * held to the room beside the pinned column.
 */
const LABEL_WIDTH = "6rem";

/** The box a pinned table scrolls in: a container its cells size against. */
export const scrollBox = {
  overflowX: "auto",
  containerType: "inline-size",
} as const;

/** The pinned table's padding, which is smaller on a narrow screen. */
export const cellPadding = {
  "--cell-pad": "16px",
  "@container (max-width: 30rem)": { "--cell-pad": "8px" },
  "& th, & td": { paddingInline: "var(--cell-pad)" },
} as const;

/** A cell of the pinned Distance column: its label at the stated width. */
export function Label({ children }: { children: React.ReactNode }) {
  return <Box sx={{ width: LABEL_WIDTH }}>{children}</Box>;
}

/**
 * A cell's content, held to the room beside the pinned Distance column. On
 * a desktop that is the whole text on one line. On a phone a long cell
 * wraps, so a swipe brings all of it into view next to its distance.
 * 100cqi is the width of the table's scroll box, and each of the two cells
 * has a padding on both sides.
 */
export function Beside({ children }: { children: React.ReactNode }) {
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
