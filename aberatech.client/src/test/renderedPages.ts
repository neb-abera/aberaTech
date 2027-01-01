import { render } from "../entry-server";

/**
 * Renders each path once, all at the same time, while a test file loads. It
 * returns a function that gives the HTML of one of those paths.
 *
 *   const page = await renderOnce(["/transition", "/technical"]);
 *   const html = await page("/transition");
 *
 * The first render of a page loads every module its lazy view imports.
 * Vitest reads and transforms those files one at a time. `make test` on
 * Windows mounts the source tree from the host. One file lookup there took
 * 4 ms to 28 ms on 31 December 2026, against 0.01 ms on the container's own
 * disk. With one CPU the first render of /transition took 17 s on that mount
 * and /fitness took over 145 s. A later render takes 0.2 s to 1.1 s. A test
 * that makes the first render pays that load inside its 15 s limit.
 *
 * A top-level await runs while Vitest collects the file. Vitest times tests
 * and hooks. It does not time collection, where a file's static imports
 * already load. Rendering 23 pages at once took 119 s on the mount. Rendering
 * the first 10 of them in turn took 115 s.
 *
 * A render that fails rejects in each test that reads that page, with the
 * error entry-server gives.
 */
export async function renderOnce(
  paths: readonly string[],
): Promise<(path: string) => Promise<string>> {
  const pages = new Map(paths.map((path) => [path, render(path)]));
  await Promise.allSettled(pages.values());
  return (path) =>
    pages.get(path) ??
    Promise.reject(new Error(`${path} is not among the paths rendered.`));
}
