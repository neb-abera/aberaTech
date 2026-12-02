/**
 * Write a Brotli copy and a gzip copy beside every text file in dist/assets,
 * after `vite build` has named them.
 *
 * A file under /assets never changes behind its name, so it is compressed
 * once, here, at the highest level each format has: Brotli quality 11 and
 * gzip level 9. The server sends the copy the browser accepts
 * (PrecompressedAssets.cs) and spends no time compressing.
 *
 * Before 2026-12-02 the server compressed each response as it was sent, at
 * its fastest level, and Cloudflare passes an origin's Brotli through as it
 * is. A browser got the entry script as 114,980 bytes of Brotli where gzip
 * was 91,366. Quality 11 makes that script 79,036.
 *
 * Zstandard has no copy. Cloudflare asks the origin for Brotli or gzip, and
 * a browser that takes Zstandard takes Brotli too.
 *
 * Every copy is read back and compared with its file before the build goes
 * on. scripts/check-page-budgets.mjs then weighs the .br files, and fails on
 * a script without one.
 */
import { readdir, readFile, writeFile } from "node:fs/promises";
import path from "node:path";
import process from "node:process";
import {
  brotliCompressSync,
  brotliDecompressSync,
  constants,
  gunzipSync,
  gzipSync,
} from "node:zlib";

const ASSETS = "dist/assets";
const TEXT = new Set([".js", ".css", ".json", ".svg"]);

let files = 0;
let plain = 0;
let brotli = 0;
let gzip = 0;

for (const name of (await readdir(ASSETS)).sort()) {
  if (!TEXT.has(path.extname(name))) continue;
  const file = path.join(ASSETS, name);
  const bytes = await readFile(file);

  const br = brotliCompressSync(bytes, {
    params: {
      [constants.BROTLI_PARAM_MODE]: constants.BROTLI_MODE_TEXT,
      [constants.BROTLI_PARAM_QUALITY]: constants.BROTLI_MAX_QUALITY,
      [constants.BROTLI_PARAM_SIZE_HINT]: bytes.length,
    },
  });
  const gz = gzipSync(bytes, { level: constants.Z_BEST_COMPRESSION });

  if (
    !brotliDecompressSync(br).equals(bytes) ||
    !gunzipSync(gz).equals(bytes)
  ) {
    throw new Error(
      `${file}: a compressed copy does not read back as the file`,
    );
  }

  await writeFile(`${file}.br`, br);
  await writeFile(`${file}.gz`, gz);
  files++;
  plain += bytes.length;
  brotli += br.length;
  gzip += gz.length;
}

if (files === 0) {
  throw new Error(
    `${ASSETS} holds no text file to compress; did the build change?`,
  );
}
process.stdout.write(
  `precompressed ${files} files in ${ASSETS}: ${plain} bytes, ${brotli} as Brotli, ${gzip} as gzip\n`,
);
