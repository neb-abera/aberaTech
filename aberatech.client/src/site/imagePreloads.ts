/**
 * One preload for an image the head already preloads.
 *
 * React's server render writes a preload link for every image marked
 * fetchPriority="high", at the start of the markup. The home page's head
 * (site/meta.ts) preloads the avatar already, ahead of every script and
 * style, and names its type. React's copy named the same files 75,848 bytes
 * later, after the page's styles. A browser fetched the avatar once either
 * way, and the page carried 234 bytes that told it nothing.
 *
 * So the prerender drops a preload from the markup when the head holds one
 * for the same files. One the head does not hold stays where React put it.
 * React does not look for these links when it hydrates, and adds none.
 */

const LINK = /<link\b[^>]*>/gi;

const attribute = (tag: string, name: string): string | undefined =>
  tag.match(new RegExp(`\\s${name}="([^"]*)"`, "i"))?.[1];

const isImagePreload = (tag: string): boolean =>
  attribute(tag, "rel") === "preload" && attribute(tag, "as") === "image";

/** The files a preload names: its srcset when it has one, else its href. */
const filesOf = (tag: string): string | undefined =>
  attribute(tag, "imagesrcset") ?? attribute(tag, "href");

export function dropRepeatedPreloads(head: string, markup: string): string {
  const held = new Set(
    [...head.matchAll(LINK)]
      .map(([tag]) => tag)
      .filter(isImagePreload)
      .map(filesOf),
  );
  return markup.replace(LINK, (tag) =>
    isImagePreload(tag) && held.has(filesOf(tag)) ? "" : tag,
  );
}
