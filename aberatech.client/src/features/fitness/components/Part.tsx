import ExpandMoreIcon from "@mui/icons-material/ExpandMoreRounded";
import Accordion from "@mui/material/Accordion";
import AccordionDetails from "@mui/material/AccordionDetails";
import AccordionSummary from "@mui/material/AccordionSummary";
import Typography from "@mui/material/Typography";
import * as React from "react";

/**
 * True inside a Part. A card that a Part already titles leaves its own
 * title out, so the heading is not said twice.
 */
const InPart = React.createContext(false);
export const useInPart = () => React.useContext(InPart);

/**
 * One collapsible section of a fitness tab. The heading is always in view,
 * so a closed tab reads as its own table of contents. The contents mount
 * the first time the section opens and stay mounted, so a value typed and
 * not saved survives closing it, and a chart measures a real width.
 */
export default function Part({
  id,
  title,
  open,
  onToggle,
  children,
}: {
  id: string;
  title: string;
  open: boolean;
  onToggle: (open: boolean) => void;
  children: React.ReactNode;
}) {
  const [seen, setSeen] = React.useState(open);
  React.useEffect(() => {
    if (open) setSeen(true);
  }, [open]);

  return (
    <Accordion
      expanded={open}
      onChange={(_, next) => onToggle(next)}
      disableGutters
      variant="outlined"
      slotProps={{ heading: { component: "h2" } }}
      sx={{ "&::before": { display: "none" } }}
    >
      <AccordionSummary
        expandIcon={<ExpandMoreIcon />}
        id={`part-${id}-header`}
      >
        <Typography variant="h6" component="span">
          {title}
        </Typography>
      </AccordionSummary>
      <AccordionDetails sx={{ pt: 0 }}>
        <InPart.Provider value={true}>{seen ? children : null}</InPart.Provider>
      </AccordionDetails>
    </Accordion>
  );
}
