import { readdirSync, readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";

const ROOT = `${process.cwd()}/src/features/fitness`;

/** The one place a mile, a pound, or a foot may be typed: the unit switch. */
const SWITCH = "components/UnitField.tsx";

/** Imperial text that stays: names, and a book's own figure in parentheses. */
const NAMES = [
  /"s\/mi"/g,
  // A race distance is a name, such as 5 mi.
  /\$\{Number\(miles\.toFixed\(2\)\)\} mi\b/g,
  // Daniels' plan by the name he gives it, after its kilometers.
  /km \(\$\{miles\} miles\)/g,
  // The title of a video.
  /Under 50 miles a week/g,
];

/** Text the page would print: the source without its comments and names. */
function printed(source: string): string {
  const code = source
    .replace(/\/\*[\s\S]*?\*\//g, "")
    .replace(/^\s*\/\/.*$/gm, "");
  return NAMES.reduce((text, name) => text.replace(name, ""), code);
}

const files = ["components", "core"].flatMap((folder) =>
  readdirSync(`${ROOT}/${folder}`)
    .filter((name) => /\.tsx?$/.test(name))
    .map((name) => `${folder}/${name}`),
);

/**
 * Neb, 2026-12-29: every calculated output on the site is metric, and every
 * input opens in metric. A race keeps its name, such as the 5 mile, and a
 * standard defined in pounds or miles names them in parentheses after the
 * metric figure.
 */
describe("the fitness pages speak metric", () => {
  it.each(files.filter((f) => f !== SWITCH))("%s", (file) => {
    const text = printed(readFileSync(`${ROOT}/${file}`, "utf8"));
    // A pace per mile, a computed number followed by an imperial unit, a box
    // that asks for one, or a week counted in miles.
    expect(text).not.toMatch(/\/mi\b/);
    expect(text).not.toMatch(/\} ?(lb|lbs|mi|miles|ft|feet|pounds)\b/);
    expect(text).not.toMatch(/\((lb|mi|miles|ft)( a week)?\)[":]/);
    expect(text).not.toMatch(/miles a week|a week in miles/i);
  });
});
