import Box from "@mui/material/Box";
import Table from "@mui/material/Table";
import type * as React from "react";

/**
 * A small table of numbers. In a card under 480 px wide its cells take 4 px
 * of padding in place of 16, and none at the card's edges. On 2027-01-01 the
 * five columns of Where the time goes were 86 px wider than their card on a
 * 393 px phone. A table still too wide scrolls inside the card.
 */
export default function NumberTable({
  children,
}: {
  children: React.ReactNode;
}) {
  return (
    <Box sx={{ overflowX: "auto", containerType: "inline-size" }}>
      <Table
        size="small"
        sx={{
          "@container (max-width: 30rem)": {
            "& th, & td": { paddingInline: "4px" },
            "& th:first-of-type, & td:first-of-type": { paddingInlineStart: 0 },
            "& th:last-of-type, & td:last-of-type": { paddingInlineEnd: 0 },
          },
        }}
      >
        {children}
      </Table>
    </Box>
  );
}
