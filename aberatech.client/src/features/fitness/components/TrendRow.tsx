import ExpandMoreIcon from "@mui/icons-material/ExpandMoreRounded";
import Accordion from "@mui/material/Accordion";
import AccordionDetails from "@mui/material/AccordionDetails";
import AccordionSummary from "@mui/material/AccordionSummary";
import * as React from "react";
import Typography from "../../../components/Words";

/**
 * One trend as a line: its name and its number. The chart opens under it.
 * The chart mounts on opening, so it measures a real width.
 */
export default function TrendRow({
  title,
  reading,
  children,
}: {
  title: string;
  reading: string;
  children: React.ReactNode;
}) {
  const id = React.useId();
  return (
    <Accordion
      disableGutters
      variant="outlined"
      slotProps={{
        heading: { component: "h3" },
        transition: { mountOnEnter: true },
      }}
    >
      <AccordionSummary
        expandIcon={<ExpandMoreIcon />}
        id={`${id}-header`}
        aria-controls={`${id}-content`}
        sx={{
          "& .MuiAccordionSummary-content": {
            flexWrap: "wrap",
            columnGap: 1.5,
            alignItems: "baseline",
          },
        }}
      >
        <Typography component="span" sx={{ fontWeight: 600 }}>
          {title}
        </Typography>{" "}
        <Typography
          component="span"
          variant="body2"
          sx={{ color: "text.secondary" }}
        >
          {reading}
        </Typography>
      </AccordionSummary>
      <AccordionDetails sx={{ pt: 0 }}>{children}</AccordionDetails>
    </Accordion>
  );
}
