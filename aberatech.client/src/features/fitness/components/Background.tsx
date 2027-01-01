import ExpandMoreIcon from "@mui/icons-material/ExpandMore";
import Accordion from "@mui/material/Accordion";
import AccordionDetails from "@mui/material/AccordionDetails";
import AccordionSummary from "@mui/material/AccordionSummary";
import * as React from "react";
import Typography from "../../../components/Words";

/**
 * A section of background the answer does not need: how the model works,
 * what it assumes, where it starts. Collapsed until opened, with its title
 * and a one-line summary showing, so the page leads with the answer.
 */
export default function Background({
  title,
  summary,
  children,
}: {
  title: string;
  /** One line shown beside the title while collapsed. */
  summary?: React.ReactNode;
  children: React.ReactNode;
}) {
  const id = React.useId();
  return (
    <Accordion
      disableGutters
      variant="outlined"
      sx={{ "&::before": { display: "none" } }}
    >
      <AccordionSummary
        expandIcon={<ExpandMoreIcon />}
        id={`${id}-header`}
        aria-controls={`${id}-content`}
      >
        <Typography variant="subtitle1" component="h3">
          {title}
          {summary ? (
            <Typography
              component="span"
              variant="body2"
              sx={{ color: "text.secondary", ml: 1 }}
            >
              {summary}
            </Typography>
          ) : null}
        </Typography>
      </AccordionSummary>
      <AccordionDetails id={`${id}-content`} sx={{ pt: 0 }}>
        {children}
      </AccordionDetails>
    </Accordion>
  );
}
