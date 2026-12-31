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

  it("reads theme.vars ?? theme outside the theme's own folder", () => {
    const outside = files.filter((file) => !file.path.startsWith("theme/"));
    expect(reads(outside, RAW_PALETTE, afterVarsChoice)).toEqual([]);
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
