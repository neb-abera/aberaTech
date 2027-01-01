import InfoOutlined from "@mui/icons-material/InfoOutlined";
import Box from "@mui/material/Box";
import ClickAwayListener from "@mui/material/ClickAwayListener";
import IconButton from "@mui/material/IconButton";
import Tooltip from "@mui/material/Tooltip";
import * as React from "react";

/**
 * A heading with its meaning one tap away: hover, focus or a click shows it
 * on a desktop, a tap on the ⓘ shows it on a phone, and a tap elsewhere
 * hides it.
 */
export default function ColumnHeading({
  column,
  meaning,
}: {
  column: string;
  meaning: string;
}) {
  const [open, setOpen] = React.useState(false);
  return (
    <ClickAwayListener onClickAway={() => setOpen(false)}>
      <Box
        component="span"
        sx={{ display: "inline-flex", alignItems: "center" }}
      >
        {column}
        <Tooltip
          title={meaning}
          arrow
          open={open}
          onOpen={() => setOpen(true)}
          onClose={() => setOpen(false)}
          // MUI's touch handling hides the meaning 1.5 s after a tap.
          disableTouchListener
          slotProps={{
            tooltip: { sx: { fontSize: 13, maxWidth: 300 } },
            // 12 px from the screen edge, so the bubble never sits flush
            // with it on a phone.
            popper: {
              modifiers: [
                { name: "preventOverflow", options: { padding: 12 } },
              ],
            },
          }}
        >
          <IconButton
            size="small"
            aria-label={`What ${column} means`}
            // Never a toggle: the hover before a click has already opened it.
            onClick={() => setOpen(true)}
            // A bare icon: the theme gives an icon button a box, which in a
            // row of headings reads as that many more buttons.
            sx={{
              "&&": {
                ml: 0,
                width: 32,
                height: 32,
                border: 0,
                backgroundColor: "transparent",
                color: "text.secondary",
              },
              "&&:hover, &&:focus-visible": { backgroundColor: "action.hover" },
            }}
          >
            <InfoOutlined sx={{ fontSize: 16 }} />
          </IconButton>
        </Tooltip>
      </Box>
    </ClickAwayListener>
  );
}

/**
 * The first column stays in view while a narrow screen scrolls the table.
 * The card behind it is translucent, so the cell turns opaque only once
 * the table is scrolled and other cells pass under it.
 */
export function pinned(scrolled: boolean) {
  return {
    position: "sticky",
    left: 0,
    zIndex: 1,
    bgcolor: scrolled ? "background.default" : "transparent",
  } as const;
}
