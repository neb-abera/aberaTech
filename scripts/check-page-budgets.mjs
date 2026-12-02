#!/usr/bin/env node
/**
 * check-page-budgets.mjs — fail when the production client build has grown
 * past the byte budgets committed in scripts/page-budgets.json.
 *
 *   node scripts/check-page-budgets.mjs <dist directory> <budgets file>
 *
 * Bytes, never milliseconds: the same build measures the same on a laptop and
 * on a shared runner, which a timing never does. Text is measured as the
 * site sends it to a browser that accepts Brotli, which every current
 * browser does:
 *
 *   a script or a stylesheet   the size of the .br copy beside it, which
 *                              tools/precompress.mjs wrote at quality 11
 *                              and the server sends as it is
 *                              (PrecompressedAssets.cs)
 *   a page                     Brotli at quality 5, the level the server
 *                              compresses a page at as it sends it
 *                              (PageCompression.cs)
 *
 * Files that are already compressed (images, fonts) are counted as they are.
 * Until 2026-12-02 text was measured gzipped at level 9, which no browser
 * received: the entry script measured 91,310 bytes here while the site sent
 * 114,980. A script with no .br copy fails, since the measure would then be
 * of a file the site does not send.
 *
 * What is measured, all of it read out of the build rather than named by
 * hand, since every asset's name carries a hash that changes with its bytes:
 *
 *   entry-js       the module script dist/index.html starts
 *   entry-css      the stylesheet it links, if it links one (the site
 *                  links none since 2026-09-28, and this budget then goes)
 *   home-initial   index.html plus everything its head makes the browser
 *                  fetch before anything else: the two above, every
 *                  modulepreload, every preload
 *   html:<route>   each prerendered page, one budget per page
 *
 * A prerendered page with no budget fails, and so does a budget for a page
 * that is no longer built, so the list cannot quietly fall out of step with
 * the site.
 *
 * A budget with too much headroom fails too. Each budget may sit at most 10%
 * above what the build measures, rounded up: ceil(measured * 1.10). A page
 * that shrinks takes its budget down in the same pull request, so the room
 * it freed cannot be spent later without anyone deciding to. An entry listed
 * under "floors" in the budgets file may sit at its floor instead, for a file
 * so small that 10% of it is a few bytes. The rule is the same for images,
 * which are counted as they are: an image that shrinks lowers the budget
 * that holds it. A file the head names that is not in the build fails too: that
 * is a preload pointing at nothing.
 *
 * The entry script is also read for the API addresses listed under
 * "entryScriptMentions" in the budgets file. It goes to every visitor, and
 * an owner page's API client imported into it by accident shows up as its
 * addresses: 27 of /api/fitness on 2026-12-02, where the page's first
 * request needs 1. More than the limit fails. Fewer fails too, and prints
 * the number to set, like a budget with headroom.
 *
 * Run by the clientbudget stage of aberaTech.Server/Dockerfile, after
 * check-page-budgets.selftest.mjs has shown this script failing on a fixture
 * that is over budget.
 */
import { existsSync, readdirSync, readFileSync, statSync } from "node:fs";
import path from "node:path";
import process from "node:process";
import { brotliCompressSync, constants } from "node:zlib";

const [distArg, budgetsArg] = process.argv.slice(2);
if (!distArg || !budgetsArg) {
  process.stderr.write(
    "usage: check-page-budgets.mjs <dist directory> <budgets file>\n",
  );
  process.exit(2);
}

const dist = path.resolve(distArg);
const {
  budgets,
  floors = {},
  entryScriptMentions = {},
} = JSON.parse(readFileSync(budgetsArg, "utf8"));

/**
 * The most a budget may be: 10% above the measured size, rounded up. In whole
 * numbers, because 100 * 1.1 is 110.00000000000001 in floating point.
 */
const ceilingFor = (actual) => Math.ceil((actual * 11) / 10);

/** What tools/precompress.mjs writes a .br copy of. */
const PRECOMPRESSED = new Set([".js", ".css", ".json", ".svg"]);

/** The quality the server compresses a page at: PageCompression.BrotliQuality. */
const PAGE_BROTLI_QUALITY = 5;

/** The .br copy the site sends in place of this file, if it should have one. */
const copyOf = (file) =>
  PRECOMPRESSED.has(path.extname(file)) ? `${file}.br` : undefined;

/** The bytes a file costs on the wire to a browser that accepts Brotli. */
function weigh(file) {
  const copy = copyOf(file);
  if (copy) return statSync(copy).size;
  const bytes = readFileSync(file);
  return path.extname(file) === ".html"
    ? brotliCompressSync(bytes, {
        params: { [constants.BROTLI_PARAM_QUALITY]: PAGE_BROTLI_QUALITY },
      }).length
    : bytes.length;
}

const failures = [];
const lower = [];
const rows = [];

function check(name, files) {
  const missing = files.filter((file) => !existsSync(file));
  for (const file of missing) {
    failures.push(
      `${name}: ${path.relative(dist, file)} is named by index.html but is not in the build`,
    );
  }
  if (missing.length > 0) return;

  const bare = files.filter((file) => {
    const copy = copyOf(file);
    return copy !== undefined && !existsSync(copy);
  });
  for (const file of bare) {
    failures.push(
      `${name}: ${path.relative(dist, file)} has no .br copy beside it. tools/precompress.mjs writes one for every script, and the site sends that copy.`,
    );
  }
  if (bare.length > 0) return;

  const actual = files.reduce((sum, file) => sum + weigh(file), 0);
  const budget = budgets[name];
  const named = files.map((file) => path.relative(dist, file)).join(", ");

  if (typeof budget !== "number") {
    failures.push(
      `${name}: no budget in ${budgetsArg} (${named} is ${actual} bytes)`,
    );
    return;
  }

  rows.push({ name, actual, budget });
  if (actual > budget) {
    failures.push(
      `${name}: ${named} is ${actual} bytes, over its budget of ${budget} by ${actual - budget}`,
    );
    return;
  }
  const ceiling = Math.max(ceilingFor(actual), floors[name] ?? 0);
  if (budget > ceiling) {
    lower.push(
      `${name}: ${named} is ${actual} bytes and its budget of ${budget} leaves more than 10% headroom; set it to ${ceiling}`,
    );
  }
}

/** Same-origin URLs of the tags in the head that match, in document order. */
function headUrls(html, tag, test) {
  const head = html.slice(0, html.indexOf("</head>"));
  const urls = [];
  for (const [element] of head.matchAll(new RegExp(`<${tag}\\b[^>]*>`, "g"))) {
    if (!test(element)) continue;
    const url = element.match(/\b(?:src|href)="(\/[^"/][^"]*)"/)?.[1];
    if (url) urls.push(path.join(dist, url));
  }
  return urls;
}

const indexFile = path.join(dist, "index.html");
if (!existsSync(indexFile)) {
  process.stderr.write(`${indexFile} does not exist; was the client built?\n`);
  process.exit(2);
}
const index = readFileSync(indexFile, "utf8");

const entryJs = headUrls(index, "script", (tag) => /type="module"/.test(tag));
const entryCss = headUrls(index, "link", (tag) => /rel="stylesheet"/.test(tag));
const preloads = headUrls(index, "link", (tag) =>
  /rel="(?:modulepreload|preload)"/.test(tag),
);

if (entryJs.length !== 1 || entryCss.length > 1) {
  process.stderr.write(
    `expected one module script and at most one stylesheet in index.html, found ${entryJs.length} and ${entryCss.length}; did the shell change?\n`,
  );
  process.exit(2);
}

check("entry-js", entryJs);
if (entryCss.length === 1) {
  check("entry-css", entryCss);
} else if ("entry-css" in budgets) {
  failures.push(
    `entry-css: has a budget but index.html links no stylesheet; remove it from ${budgetsArg}`,
  );
}
check("home-initial", [indexFile, ...entryJs, ...entryCss, ...preloads]);

// The API addresses the entry script names, against their limits.
if (existsSync(entryJs[0])) {
  const script = readFileSync(entryJs[0], "utf8");
  const named = path.relative(dist, entryJs[0]);
  for (const [address, limit] of Object.entries(entryScriptMentions)) {
    const count = script.split(address).length - 1;
    const times = `${count} ${count === 1 ? "time" : "times"}`;
    if (count > limit) {
      failures.push(
        `entry-js: ${named} names "${address}" ${times}, over its limit of ${limit}. The entry script goes to every visitor. Import the address from site/firstRequests.ts and leave the API client in its page's chunk.`,
      );
    } else if (count < limit) {
      lower.push(
        `entry-js: ${named} names "${address}" ${times} and its limit is ${limit}. Set it to ${count}.`,
      );
    }
  }
}

// Every prerendered page: dist/index.html and dist/<route>/index.html.
function pages(directory, route = "") {
  const found = [];
  for (const entry of readdirSync(directory)) {
    const full = path.join(directory, entry);
    if (entry === "assets") continue;
    if (statSync(full).isDirectory()) {
      found.push(...pages(full, `${route}/${entry}`));
    } else if (entry === "index.html") {
      found.push({ route: route === "" ? "/" : route, file: full });
    }
  }
  return found;
}

const built = pages(dist).sort((a, b) => a.route.localeCompare(b.route));
for (const page of built) {
  check(`html:${page.route}`, [page.file]);
}

for (const name of Object.keys(floors)) {
  if (!(name in budgets)) {
    failures.push(
      `${name}: has a floor but no budget; remove it from floors in ${budgetsArg}`,
    );
  }
}

for (const name of Object.keys(budgets)) {
  if (
    name.startsWith("html:") &&
    !built.some((page) => `html:${page.route}` === name)
  ) {
    failures.push(
      `${name}: has a budget but is not in the build; remove it from ${budgetsArg}`,
    );
  }
}

const width = Math.max(...rows.map((row) => row.name.length));
for (const row of rows) {
  const used = ((row.actual / row.budget) * 100).toFixed(0).padStart(3);
  process.stdout.write(
    `${row.name.padEnd(width)}  ${String(row.actual).padStart(8)} / ${String(row.budget).padStart(8)} bytes  ${used}%\n`,
  );
}

if (failures.length > 0) {
  process.stderr.write(
    `\npage budgets: ${failures.length} over or unaccounted for\n`,
  );
  for (const failure of failures) process.stderr.write(`  ${failure}\n`);
  process.stderr.write(
    "\nIf the growth is deliberate, raise the number in scripts/page-budgets.json in the same pull request and say why there.\n",
  );
}
if (lower.length > 0) {
  process.stderr.write(
    `\npage budgets: ${lower.length} with more headroom than 10%\n`,
  );
  for (const entry of lower) process.stderr.write(`  ${entry}\n`);
  process.stderr.write(
    "\nThe build got smaller. Lower each number in scripts/page-budgets.json to the one printed, in this same pull request.\n",
  );
}
if (failures.length > 0 || lower.length > 0) process.exit(1);

process.stdout.write("page budgets: all within budget\n");
