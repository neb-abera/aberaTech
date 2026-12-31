/**
 * A color drawn in script comes from the page's variables, so it follows
 * the scheme the visitor picked. With CSS theme variables, MUI's provider
 * gives useTheme() the palette of the scheme the site opens in, in every
 * scheme (createCssVarsProvider.js, MUI 9.6.0), and this site opens in
 * dark. On 2026-12-31 the fitness charts read theme.palette, and in light
 * mode they drew the dark scheme's colors. The browser suite measures the
 * painted colors (e2e/fitness.owner.spec.ts). This holds the rule for every
 * file.
 */

import { readdirSync, readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";

const src = new URL("../../", import.meta.url);

function sources(): { path: string; text: string }[] {
  return readdirSync(src, { recursive: true, encoding: "utf8" })
    .map((path) => path.replace(/\\/g, "/"))
    .filter(
      (path) =>
        /\.tsx?$/.test(path) &&
        !path.includes("__tests__/") &&
        !/\.test\.tsx?$/.test(path) &&
        !path.startsWith("test/"),
    )
    .map((path) => ({
      path,
      text: withoutComments(readFileSync(new URL(path, src), "utf8")),
    }));
}

/** The code alone, on its own lines: a comment may name what it forbids. */
function withoutComments(text: string): string {
  return text
    .replace(/\/\*[\s\S]*?\*\//g, (block) => block.replace(/[^\n]/g, " "))
    .replace(/(^|\s)\/\/.*$/gm, "$1");
}

/** Each match of the pattern, as "file:line". */
function reads(
  files: { path: string; text: string }[],
  pattern: RegExp,
  allowed: (before: string) => boolean = () => false,
): string[] {
  const found: string[] = [];
  for (const { path, text } of files) {
    for (const match of text.matchAll(pattern)) {
      const before = text.slice(0, match.index);
      if (allowed(before)) continue;
      found.push(`${path}:${before.split("\n").length}`);
    }
  }
  return found;
}

/** The palette read off the theme object, in each way script can write it. */
const RAW_PALETTE =
  /\btheme\.palette\b|useTheme\(\)\.palette\b|\{[^{}]*\bpalette\b[^{}]*\}\s*=\s*(?:useTheme\(\)|theme)\s*;/g;

/** The half of `theme.vars ? a : b` that runs only without variables. */
const afterVarsChoice = (before: string) =>
  /\btheme\.vars\s*\?[^;?]*:[^;?]*$/.test(before.slice(-240));

describe("a color drawn in script", () => {
  const files = sources();

  it("finds the client's files", () => {
    expect(files.length).toBeGreaterThan(100);
    expect(files.map((file) => file.path)).toContain(
      "features/fitness/components/ContourPlot.tsx",
    );
  });

  it("never asks the theme object which scheme is showing", () => {
    expect(reads(files, /\bpalette\.mode\b/g)).toEqual([]);
  });

  it("reads the palette off theme.vars ?? theme", () => {
    expect(reads(files, RAW_PALETTE, afterVarsChoice)).toEqual([]);
  });

  it("catches each way to write the read, and passes the two that follow the scheme", () => {
    const one = (text: string) =>
      reads([{ path: "Chart.tsx", text }], RAW_PALETTE, afterVarsChoice);
    expect(one("const ink = theme.palette.text.primary;")).toEqual([
      "Chart.tsx:1",
    ]);
    expect(one("\nconst { palette } = useTheme();")).toEqual(["Chart.tsx:2"]);
    expect(one("const { palette } = theme;")).toEqual(["Chart.tsx:1"]);
    expect(one("const ink = useTheme().palette.divider;")).toEqual([
      "Chart.tsx:1",
    ]);
    expect(
      one(withoutComments("// theme.palette does not.\n{/* theme.palette */}")),
    ).toEqual([]);
    expect(one("const { palette } = theme.vars ?? theme;")).toEqual([]);
    expect(one("const ink = (theme.vars || theme).palette.divider;")).toEqual(
      [],
    );
    expect(
      one(
        "color: theme.vars\n  ? channel(theme.vars.palette.x)\n  : alpha(theme.palette.x, 0.4),",
      ),
    ).toEqual([]);
    expect(
      reads(
        [{ path: "Chart.tsx", text: 'theme.palette.mode === "dark"' }],
        /\bpalette\.mode\b/g,
      ),
    ).toEqual(["Chart.tsx:1"]);
  });
});

/**
 * An accent's main shade is a line's color, a fill's, or a border's. As
 * small words on the light page warning.main measured 2.72 to 1 and
 * success.main 2.36 to 1 on 2026-12-31. Words take accentText (the theme
 * holds its shades, and contrast.test.ts measures them). The browser suite
 * walks the words it can reach on each fitness tab. This holds the fitness
 * and pace files for the states it cannot reach, such as a scored forecast.
 */
const ACCENT_MAIN = /"(?:primary|success|warning|error|info|secondary)\.main"/g;

/** The shade is a background or a border when the line says so. */
const paintsASurface = (before: string) =>
  /\b(?:bgcolor|backgroundColor|borderColor):[^\n]*$/.test(before);

describe("a word in an accent color", () => {
  const files = sources().filter((file) =>
    /^features\/(?:fitness|pace)\//.test(file.path),
  );

  it("is written in accentText on the fitness and pace pages", () => {
    expect(files.length).toBeGreaterThan(20);
    expect(reads(files, ACCENT_MAIN, paintsASurface)).toEqual([]);
  });

  it("catches a word in a main shade, and passes a surface", () => {
    const one = (text: string) =>
      reads([{ path: "Card.tsx", text }], ACCENT_MAIN, paintsASurface);
    expect(one('sx={{ color: "error.main" }}')).toEqual(["Card.tsx:1"]);
    expect(one('\nreturn ok ? "success.main" : "warning.main";')).toEqual([
      "Card.tsx:2",
      "Card.tsx:2",
    ]);
    expect(one('<Findings color="warning.main" />')).toEqual(["Card.tsx:1"]);
    expect(one('bgcolor: "primary.main",')).toEqual([]);
    expect(one('borderColor: dragging ? "primary.main" : "divider",')).toEqual(
      [],
    );
    expect(one('sx={{ color: "accentText.error" }}')).toEqual([]);
  });
});
