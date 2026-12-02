import { siteOrigin } from "./meta";
import { routes, unlisted } from "./routes";

/**
 * The pages a search engine may list: every route the app serves that the
 * navigation reaches. The unlisted ones (the owner's queue, bookmarks and
 * plan) show a visitor a sign-in button, which is nothing to index, and
 * robotsTxt below disallows them for the same reason.
 */
export function sitemapRoutes(): string[] {
  return routes
    .map((route) => route.path)
    .filter((path) => !(path in unlisted));
}

/** The sitemap document, written to dist/sitemap.xml by tools/prerender.mjs. */
export function sitemapXml(paths: string[] = sitemapRoutes()): string {
  const urls = paths.map(
    (path) =>
      `  <url><loc>${siteOrigin}${path === "/" ? "/" : path}</loc></url>`,
  );
  return [
    '<?xml version="1.0" encoding="UTF-8"?>',
    '<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">',
    ...urls,
    "</urlset>",
    "",
  ].join("\n");
}

/**
 * robots.txt, written to dist/robots.txt by tools/prerender.mjs: the API
 * and every unlisted route, from the same map the sitemap leaves them out
 * by. Until 2026-12-02 the file was written by hand, and it named 6 of the
 * 11 unlisted routes.
 *
 * Each route gets two rules. A Disallow is a prefix, so a bare "/plan" also
 * covered /planner, which the sitemap lists. "/plan$" is that page alone
 * and "/plan/" is whatever sits under it (RFC 9309, section 2.2.3).
 */
export function robotsTxt(): string {
  return [
    "User-agent: *",
    "Disallow: /api/",
    ...Object.keys(unlisted).flatMap((path) => [
      `Disallow: ${path}$`,
      `Disallow: ${path}/`,
    ]),
    "",
    `Sitemap: ${siteOrigin}/sitemap.xml`,
    "",
  ].join("\n");
}
