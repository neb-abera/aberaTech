import { styled } from "@mui/material/styles";

/**
 * A word on a hand-rolled SVG chart, in an accent color.
 *
 * The accent's main shade is the color of a line. As 11 px words on the light
 * page it measured 2.72 to 1 for warning, 2.36 for success, and 4.04 for
 * primary on 2026-12-31, under the 4.5 to 1 that WCAG 2.2 asks of small text.
 * The dark shade on the light page and the light shade on the dark page are
 * 6.3 to 1 or more, on the page and on a card.
 */
const AccentWord = styled("text", {
  shouldForwardProp: (prop) => prop !== "accent",
})<{ accent: "primary" | "success" | "warning" }>(({ theme, accent }) => {
  // The variables follow the scheme on the page. theme.palette does not.
  const { palette } = theme.vars || theme;
  return {
    fill: palette[accent].dark,
    ...theme.applyStyles("dark", { fill: palette[accent].light }),
  };
});

export default AccentWord;
