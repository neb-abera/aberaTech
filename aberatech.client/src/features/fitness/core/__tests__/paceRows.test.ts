import { readdirSync, readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";
import {
  bandEnds,
  bandRow,
  type PaceRow,
  paceRows,
  paceText,
  speedText,
} from "../paceRows";
import { pacesSummary, scrambledBands } from "./paces.fixture";

const zones = (rows: PaceRow[]) => rows.map((row) => row.zone);

const lactate = (rows: PaceRow[]) => {
  const row = rows.find((r) => r.kind === "lactate");
  return row?.kind === "lactate" ? row : undefined;
};

describe("speedText", () => {
  const rows = paceRows(pacesSummary(306));
  const belt = (secPerKm: number) => `belt ${secPerKm}`;

  it("prints a band's speeds as the server sent them, faster end first", () => {
    // 5:40 to 6:40 per km. The server's 10.1 and 8.6 are printed, and the
    // converter is never asked.
    const easy = bandRow(rows, "E");
    expect(easy && speedText(easy, belt)).toBe("10.1 to 8.6");
    const threshold = bandRow(rows, "T");
    expect(threshold && speedText(threshold, belt)).toBe("12.0 to 11.5");
  });

  it("converts the logged LT pace, which is no band", () => {
    const logged = rows.find((row) => row.kind === "lactate");
    expect(logged && speedText(logged, belt)).toBe("belt 306");
  });
});

describe("paceRows", () => {
  it("puts the bands in Daniels' order with LT directly after T", () => {
    // Neb, 2026-12-31: "LT pace isn't in a spot that makes sense". The
    // Calculators tab listed it last, under R.
    expect(zones(paceRows(pacesSummary(306)))).toEqual([
      "E",
      "Mod",
      "M",
      "T",
      "LT",
      "I",
      "R",
    ]);
  });

  it("keeps LT after T whatever its pace, and says where it falls against T", () => {
    // T is 4:46 to 5:00 here. A logged pace may be slower than the band,
    // inside it, or faster than the Interval band.
    const cases: [number, string][] = [
      [306, "6 s per km slower than your T band"],
      [300, "inside your T band"],
      [293, "inside your T band"],
      [286, "inside your T band"],
      [278, "8 s per km faster than your T band"],
      [248, "38 s per km faster than your T band"],
    ];
    for (const [pace, words] of cases) {
      const rows = paceRows(pacesSummary(pace));
      expect(zones(rows).indexOf("LT")).toBe(zones(rows).indexOf("T") + 1);
      expect(lactate(rows)?.secPerKm).toBe(pace);
      expect(lactate(rows)?.againstThreshold).toBe(words);
    }
  });

  it("leaves LT out when none is logged, and when no band is sent", () => {
    expect(zones(paceRows(pacesSummary(null)))).toEqual([
      "E",
      "Mod",
      "M",
      "T",
      "I",
      "R",
    ]);
    expect(paceRows(pacesSummary(306, []))).toEqual([]);
  });

  it("puts LT after M when no T band is sent, with nothing to compare", () => {
    const rows = paceRows(
      pacesSummary(
        306,
        scrambledBands.filter((band) => band.zone !== "T"),
      ),
    );
    expect(zones(rows)).toEqual(["E", "Mod", "M", "LT", "I", "R"]);
    expect(lactate(rows)?.againstThreshold).toBe(null);
  });

  it("keeps a zone it has no place for, after the ones it knows", () => {
    const rows = paceRows(
      pacesSummary(306, [
        {
          zone: "FR",
          name: "Fast repetition",
          purpose: "speed",
          fastSecPerKm: 228,
          slowSecPerKm: 236,
          kmhLow: 14.6,
          kmhHigh: 15.1,
        },
        ...scrambledBands,
      ]),
    );
    expect(zones(rows)).toEqual(["E", "Mod", "M", "T", "LT", "I", "R", "FR"]);
  });
});

describe("bandEnds", () => {
  it("gives every band faster end first, as Daniels prints it", () => {
    // Daniels' Running Formula, 4th edition, Table 5.2, page 80: "7:27-8:14"
    // per km for Easy at VDOT 30.
    for (const band of scrambledBands) {
      const [first, second] = bandEnds(band);
      expect(first).toBe(band.fastSecPerKm);
      expect(second).toBe(band.slowSecPerKm);
      expect(first).toBeLessThan(second);
    }
  });
});

describe("paceText", () => {
  const seconds = (secPerKm: number) => `${secPerKm} s`;

  it("writes a band faster end first, in any format", () => {
    const rows = paceRows(pacesSummary(null));
    for (const row of rows) {
      if (row.kind !== "band") continue;
      expect(paceText(row, seconds)).toBe(
        `${row.fastSecPerKm} s to ${row.slowSecPerKm} s`,
      );
    }
    expect(rows.length).toBeGreaterThan(0);
  });

  it("writes the logged pace once, with no range", () => {
    const logged = lactate(paceRows(pacesSummary(306)));
    expect(logged && paceText(logged, seconds)).toBe("306 s");
  });
});

const ROOT = `${process.cwd()}/src/features`;

/** Every source file under a folder, tests left out. */
function sources(folder: string): string[] {
  return readdirSync(`${ROOT}/${folder}`, { withFileTypes: true }).flatMap(
    (entry) => {
      const path = `${folder}/${entry.name}`;
      if (entry.isDirectory()) {
        return entry.name === "__tests__" ? [] : sources(path);
      }
      return /\.tsx?$/.test(entry.name) ? [path] : [];
    },
  );
}

/** The source without its comments. */
const code = (file: string) =>
  readFileSync(`${ROOT}/${file}`, "utf8")
    .replace(/\/\*[\s\S]*?\*\//g, "")
    .replace(/^\s*\/\/.*$/gm, "");

/**
 * The files that may walk the pace bands. paceRows orders the rows of every
 * list. The pace scale draws each band as a mark and places it by its speed.
 */
const WALKERS = ["fitness/core/paceRows.ts", "pace/core/scale.ts"];

/** A loop over the bands, or a list of zone letters to order them by. */
const WALKS = [
  /trainingPaces\s*\.\s*(map|flatMap|filter|forEach|reduce|sort|toSorted)\b/,
  /\bof\s+[\w.]*trainingPaces\b/,
  /\[\s*"E"\s*,/,
];

/** A page that prints the logged LT pace reads it from paceRows. */
const LT_READERS = [
  "fitness/core/paceRows.ts",
  "fitness/core/api.ts",
  // The scale places the LT mark by its speed.
  "pace/components/PaceScaleCard.tsx",
];

/** The one file that turns a road pace into a treadmill speed. */
const BELT = "fitness/components/TreadmillGradeCard.tsx";

describe("one order for the pace rows", () => {
  const files = sources("fitness").concat(sources("pace"));

  it("finds the files it guards", () => {
    expect(files).toContain("fitness/components/TrainingPacesCard.tsx");
    expect(files).toContain("fitness/components/DanielsPlan.tsx");
    for (const file of [...WALKERS, ...LT_READERS, BELT]) {
      expect(files).toContain(file);
    }
  });

  it.each(files.filter((file) => !WALKERS.includes(file)))(
    "%s takes the bands' order from paceRows",
    (file) => {
      const text = code(file);
      for (const walk of WALKS) expect(text).not.toMatch(walk);
    },
  );

  it.each(files.filter((file) => !LT_READERS.includes(file)))(
    "%s takes the LT pace's place from paceRows",
    (file) => {
      expect(code(file)).not.toMatch(/\bltSecondsPerKm\b/);
    },
  );

  it.each(files.filter((file) => file !== BELT))(
    "%s takes a treadmill speed from beltKmh",
    (file) => {
      expect(code(file)).not.toMatch(/\bbeltPace\s*\(/);
    },
  );

  // A converter handed to paceText turns a band's two paces into speeds on
  // the client. The plan's steps carry the server's speeds, and the two could
  // round apart. speedText prints the server's.
  it.each(files)("%s takes a band's treadmill speed from speedText", (file) => {
    expect(code(file)).not.toMatch(/paceText\(\s*[\w.]+,\s*[^)]*belt/i);
  });
});
