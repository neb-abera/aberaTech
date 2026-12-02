#!/usr/bin/env node
/**
 * check-page-budgets.selftest.mjs — show check-page-budgets.mjs failing.
 *
 * A gate that has only ever been seen to pass is not yet a gate. This builds
 * small fixture sites and runs the real script against them as the Dockerfile
 * does, asserting on the exit code and on the message: within budget passes;
 * an entry script over budget fails and names the file; so does a page over
 * budget; a page nobody budgeted for fails; a budget for a page that is gone
 * fails; and a preload that points at nothing fails. A budget more than 10%
 * above what it measures fails and prints the number to set, one exactly 10%
 * above passes, and a floor lets an entry sit at the floor and no higher.
 * A page one byte over its budget fails. A script with no .br copy beside
 * it fails, because the copy is what the site sends. An entry script that
 * names an API address more often than its limit fails, and so does a limit
 * above the count.
 *
 * Exits non-zero, naming the case, if the checker gets any of them wrong.
 */
import { spawnSync } from "node:child_process";
import {
  mkdirSync,
  mkdtempSync,
  readFileSync,
  rmSync,
  writeFileSync,
} from "node:fs";
import os from "node:os";
import path from "node:path";
import process from "node:process";
import { fileURLToPath } from "node:url";
import { brotliCompressSync, constants } from "node:zlib";

const checker = path.join(
  path.dirname(fileURLToPath(import.meta.url)),
  "check-page-budgets.mjs",
);

/** Bytes no compressor can shrink much, the same ones every run. */
function noise(length) {
  let state = 0x2545f491;
  let out = "";
  while (out.length < length) {
    state = (Math.imul(state, 1664525) + 1013904223) >>> 0;
    out += state.toString(36);
  }
  return out.slice(0, length);
}

function site({
  scriptBytes = 200,
  guideBytes = 200,
  preload = true,
  stylesheet = true,
  precompressed = true,
  mentions = 1,
} = {}) {
  const root = mkdtempSync(path.join(os.tmpdir(), "page-budgets-"));
  const dist = path.join(root, "dist");
  mkdirSync(path.join(dist, "assets"), { recursive: true });
  mkdirSync(path.join(dist, "guide"), { recursive: true });

  const head = [
    '<script type="module" crossorigin src="/assets/index-fixture.js"></script>',
    stylesheet
      ? '<link rel="stylesheet" crossorigin href="/assets/index-fixture.css">'
      : "",
    preload
      ? '<link rel="preload" as="image" href="/assets/avatar-fixture.webp" type="image/webp" />'
      : '<link rel="preload" as="image" href="/assets/gone-fixture.webp" type="image/webp" />',
  ].join("");

  writeFileSync(
    path.join(dist, "index.html"),
    `<html><head>${head}</head><body>home</body></html>`,
  );
  writeFileSync(
    path.join(dist, "guide", "index.html"),
    `<html><head></head><body>${noise(guideBytes)}</body></html>`,
  );
  // The build writes a .br copy beside every script and stylesheet
  // (tools/precompress.mjs), and the checker weighs the copy.
  const text = {
    "index-fixture.js": `${noise(scriptBytes)}${'fetch("/api/fitness/me");'.repeat(mentions)}`,
    "index-fixture.css": "body{}",
  };
  for (const [name, content] of Object.entries(text)) {
    const file = path.join(dist, "assets", name);
    writeFileSync(file, content);
    if (precompressed) writeFileSync(`${file}.br`, brotliCompressSync(content));
  }
  writeFileSync(path.join(dist, "assets", "avatar-fixture.webp"), noise(100));

  return { root, dist };
}

/**
 * What the checker counts for a file: the .br copy of a script or a
 * stylesheet, Brotli at quality 5 for a page, bytes for an image.
 */
function weigh(file) {
  if (file.endsWith(".webp")) return readFileSync(file).length;
  if (!file.endsWith(".html")) return readFileSync(`${file}.br`).length;
  return brotliCompressSync(readFileSync(file), {
    params: { [constants.BROTLI_PARAM_QUALITY]: 5 },
  }).length;
}

/**
 * The fixture's sizes, as the checker will measure them, and budgets set
 * exactly at the ratchet's edge: ceil(measured * 1.1). entry-css has a floor
 * of 1000, as a stylesheet that small would need.
 */
function measure(options) {
  const { root, dist } = site(options);
  const at = (file) => weigh(path.join(dist, file));
  const js = at("assets/index-fixture.js");
  const css =
    options?.stylesheet === false ? 0 : at("assets/index-fixture.css");
  const sizes = {
    "entry-js": js,
    ...(css > 0 ? { "entry-css": css } : {}),
    "home-initial":
      at("index.html") + js + css + at("assets/avatar-fixture.webp"),
    "html:/": at("index.html"),
    "html:/guide": at("guide/index.html"),
  };
  rmSync(root, { recursive: true, force: true });
  return sizes;
}
const measured = measure();
const edge = (bytes) => Math.ceil((bytes * 11) / 10);
/** Budgets at the edge for the fixture that links no stylesheet. */
const bare = Object.fromEntries(
  Object.entries(measure({ stylesheet: false })).map(([name, bytes]) => [
    name,
    edge(bytes),
  ]),
);
const floors = { "entry-css": 1000 };
const entryScriptMentions = { "/api/fitness/": 1 };
const roomy = {
  ...Object.fromEntries(
    Object.entries(measured).map(([name, bytes]) => [name, edge(bytes)]),
  ),
  "entry-css": 1000,
};

const cases = [
  {
    name: "a build with every budget exactly 10% above what it measures passes",
    exit: 0,
    says: "all within",
  },
  {
    name: "an entry script over budget fails and is named",
    site: { scriptBytes: 5000 },
    exit: 1,
    says: "entry-js: assets/index-fixture.js is",
  },
  {
    name: "a page over budget fails and is named",
    site: { guideBytes: 5000 },
    exit: 1,
    says: "html:/guide: guide/index.html is",
  },
  {
    name: "a page with no budget fails",
    budgets: { ...roomy, "html:/guide": undefined },
    exit: 1,
    says: "html:/guide: no budget",
  },
  {
    name: "a budget for a page that is not built fails",
    budgets: { ...roomy, "html:/retired": 1000 },
    exit: 1,
    says: "html:/retired: has a budget but is not in the build",
  },
  {
    name: "a budget more than 10% above what it measures fails and prints the number to set",
    budgets: { ...roomy, "html:/guide": edge(measured["html:/guide"]) + 1 },
    exit: 1,
    says: `html:/guide: guide/index.html is ${measured["html:/guide"]} bytes and its budget of ${edge(measured["html:/guide"]) + 1} leaves more than 10% headroom; set it to ${edge(measured["html:/guide"])}`,
  },
  {
    name: "a budget far below its page's size once the page shrinks fails too",
    budgets: { ...roomy, "entry-js": measured["entry-js"] * 2 },
    exit: 1,
    says: `entry-js: assets/index-fixture.js is ${measured["entry-js"]} bytes and its budget of ${measured["entry-js"] * 2} leaves more than 10% headroom; set it to ${edge(measured["entry-js"])}`,
  },
  {
    name: "a budget with headroom tells the author to lower it in this pull request",
    budgets: { ...roomy, "html:/": edge(measured["html:/"]) + 1 },
    exit: 1,
    says: "Lower each number in scripts/page-budgets.json to the one printed, in this same pull request.",
  },
  {
    name: "a page one byte over its budget fails",
    budgets: { ...roomy, "html:/guide": measured["html:/guide"] - 1 },
    exit: 1,
    says: `html:/guide: guide/index.html is ${measured["html:/guide"]} bytes, over its budget of ${measured["html:/guide"] - 1} by 1`,
  },
  {
    name: "a page exactly at its budget passes",
    budgets: { ...roomy, "html:/guide": measured["html:/guide"] },
    exit: 0,
    says: "all within",
  },
  {
    name: "a script with no .br copy beside it fails",
    site: { precompressed: false },
    exit: 1,
    says: "entry-js: assets/index-fixture.js has no .br copy beside it",
  },
  {
    name: "an entry script that names an API address more often than its limit fails",
    site: { mentions: 2 },
    budgets: Object.fromEntries(
      Object.entries(measure({ mentions: 2 })).map(([name, bytes]) => [
        name,
        name === "entry-css" ? 1000 : edge(bytes),
      ]),
    ),
    exit: 1,
    says: 'entry-js: assets/index-fixture.js names "/api/fitness/" 2 times, over its limit of 1',
  },
  {
    name: "a limit above what the entry script names fails and prints the number to set",
    entryScriptMentions: { "/api/fitness/": 2 },
    exit: 1,
    says: 'entry-js: assets/index-fixture.js names "/api/fitness/" 1 time and its limit is 2. Set it to 1.',
  },
  {
    name: "an entry script that names none of a limited address passes at a limit of 0",
    site: { mentions: 0 },
    budgets: Object.fromEntries(
      Object.entries(measure({ mentions: 0 })).map(([name, bytes]) => [
        name,
        name === "entry-css" ? 1000 : edge(bytes),
      ]),
    ),
    entryScriptMentions: { "/api/fitness/": 0 },
    exit: 0,
    says: "all within",
  },
  {
    name: "an entry with a floor may sit at its floor",
    budgets: roomy,
    exit: 0,
    says: "entry-css",
  },
  {
    name: "an entry with a floor fails one byte above it",
    budgets: { ...roomy, "entry-css": 1001 },
    exit: 1,
    says: "entry-css: assets/index-fixture.css is",
  },
  {
    name: "without its floor, the same entry fails",
    floors: {},
    exit: 1,
    says: "entry-css: assets/index-fixture.css is",
  },
  {
    name: "a floor for an entry with no budget fails",
    floors: { ...floors, "html:/retired": 1000 },
    exit: 1,
    says: "html:/retired: has a floor but no budget",
  },
  {
    name: "a preload of a file that is not in the build fails",
    site: { preload: false },
    exit: 1,
    says: "assets/gone-fixture.webp is named by index.html but is not in the build",
  },
  {
    name: "a build that links no stylesheet passes without its budget",
    site: { stylesheet: false },
    budgets: bare,
    floors: {},
    exit: 0,
    says: "all within",
  },
  {
    name: "a stylesheet budget with no stylesheet linked fails",
    site: { stylesheet: false },
    budgets: { ...bare, "entry-css": 1000 },
    exit: 1,
    says: "entry-css: has a budget but index.html links no stylesheet",
  },
];

let wrong = 0;
for (const test of cases) {
  const { root, dist } = site(test.site);
  const budgetsFile = path.join(root, "budgets.json");
  writeFileSync(
    budgetsFile,
    JSON.stringify({
      budgets: test.budgets ?? roomy,
      floors: test.floors ?? floors,
      entryScriptMentions: test.entryScriptMentions ?? entryScriptMentions,
    }),
  );

  const run = spawnSync(process.execPath, [checker, dist, budgetsFile], {
    encoding: "utf8",
  });
  const output = `${run.stdout}${run.stderr}`;
  const ok = run.status === test.exit && output.includes(test.says);

  process.stdout.write(`${ok ? "ok  " : "FAIL"} ${test.name}\n`);
  if (!ok) {
    wrong++;
    process.stdout.write(
      `     expected exit ${test.exit} and "${test.says}"; got exit ${run.status}:\n${output}\n`,
    );
  }

  rmSync(root, { recursive: true, force: true });
}

if (wrong > 0) {
  process.stderr.write(
    `check-page-budgets selftest: ${wrong} of ${cases.length} wrong\n`,
  );
  process.exit(1);
}
process.stdout.write(
  `check-page-budgets selftest: the checker fails when it should (${cases.length} cases)\n`,
);
