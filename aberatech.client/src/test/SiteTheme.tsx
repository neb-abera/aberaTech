import { createTheme, ThemeProvider } from "@mui/material/styles";
import type { ReactNode } from "react";
import { colorSchemes } from "../theme/themePrimitives";

const theme = createTheme({
  palette: { mode: "light", ...colorSchemes.light.palette },
});

/**
 * The site's light palette, as a wrapper for `render`.
 *
 * A chart reads `palette.accentText` for a line and the word that names it.
 * MUI's default theme holds no such key, so a chart mounted outside the
 * site's theme throws.
 */
export default function SiteTheme({ children }: { children: ReactNode }) {
  return <ThemeProvider theme={theme}>{children}</ThemeProvider>;
}
