import { styled } from "@mui/material/styles";

/**
 * A word on a hand-rolled SVG chart, in an accent color.
 *
 * The accent's main shade is the color of a line. As 11 px words on the light
 * page it measured 2.72 to 1 for warning, 2.36 for success, and 4.04 for
 * primary on 2026-12-31, under the 4.5 to 1 that WCAG 2.2 asks of small text.
 * The word takes the scheme's accentText shade. The line the word names takes
 * the same shade, so the two read as one thing.
 */
const AccentWord = styled("text", {
  shouldForwardProp: (prop) => prop !== "accent",
})<{ accent: "primary" | "success" | "warning" }>(({ theme, accent }) => ({
  // The variables follow the scheme on the page. theme.palette does not.
  fill: (theme.vars || theme).palette.accentText[accent],
}));

export default AccentWord;
