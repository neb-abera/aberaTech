import Box from "@mui/material/Box";
import MuiTypography from "@mui/material/Typography";
import * as React from "react";

const DATE = /(\d{4}-\d\d-\d\d)/;

/** The text with each date, such as 2030-01-31, held on one line. */
export function keepDates(text: string): React.ReactNode {
  const parts = text.split(DATE);
  if (parts.length === 1) return text;
  return parts.map((part, i) =>
    i % 2 === 0 ? (
      part
    ) : (
      // biome-ignore lint/suspicious/noArrayIndexKey: the parts of one string keep their order.
      <Box key={i} component="span" sx={{ whiteSpace: "nowrap" }}>
        {part}
      </Box>
    ),
  );
}

/** The same for a sentence made of parts, and for parts inside a fragment. */
function holdDates(children: React.ReactNode): React.ReactNode {
  return React.Children.map(children, (child) => {
    if (typeof child === "string") return keepDates(child);
    if (
      React.isValidElement<React.PropsWithChildren>(child) &&
      child.type === React.Fragment
    )
      return holdDates(child.props.children);
    return child;
  });
}

/**
 * MUI's Typography, which keeps a date whole at the end of a line. Safari and
 * Firefox on an iPhone break a line after a hyphen, and a date read "2030-01-"
 * with its day on the next line. The fitness pages import this one.
 */
const Words = React.forwardRef<
  HTMLElement,
  React.ComponentProps<typeof MuiTypography>
>(function Words({ children, ...rest }, ref) {
  return (
    <MuiTypography ref={ref} {...rest}>
      {holdDates(children)}
    </MuiTypography>
  );
}) as unknown as typeof MuiTypography;

export default Words;
