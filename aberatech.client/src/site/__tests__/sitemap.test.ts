/**
 * The sitemap lists what the navigation reaches and nothing the owner keeps
 * behind a sign-in.
 */
import { describe, expect, it } from "vitest";
import { prerenderedRoutes } from "../prerenderedRoutes";
import { routes, unlisted } from "../routes";
import { robotsTxt, sitemapRoutes, sitemapXml } from "../sitemap";

describe("sitemap", () => {
  it("lists every navigable route and none of the unlisted ones", () => {
    const listed = sitemapRoutes();
    const navigable = routes
      .map((route) => route.path)
      .filter((path) => !(path in unlisted));
    expect(listed).toEqual(navigable);
    for (const path of Object.keys(unlisted)) {
      expect(listed).not.toContain(path);
    }
  });

  it("includes every prerendered page but the unlisted ones", () => {
    // /links is prerendered for its first paint, not for a search engine:
    // what it bakes is a title and a spinner.
    const listed = sitemapRoutes();
    for (const path of prerenderedRoutes) {
      if (path in unlisted) continue;
      expect(listed).toContain(path);
    }
  });

  it("writes one absolute URL per page, the home page with its slash", () => {
    const xml = sitemapXml(["/", "/guides", "/schedule/admin"]);
    expect(xml.startsWith('<?xml version="1.0" encoding="UTF-8"?>')).toBe(true);
    expect(xml).toContain("<loc>https://abera.tech/</loc>");
    expect(xml).toContain("<loc>https://abera.tech/guides</loc>");
    expect(xml).toContain("<loc>https://abera.tech/schedule/admin</loc>");
    expect(xml.match(/<url>/g)).toHaveLength(3);
    expect(xml.endsWith("</urlset>\n")).toBe(true);
  });
});

/** Whether a robots.txt rule covers a path: a prefix, or the whole path when the rule ends in "$". */
function covers(rule: string, path: string): boolean {
  return rule.endsWith("$")
    ? path === rule.slice(0, -1)
    : path.startsWith(rule);
}

describe("robots.txt", () => {
  const rules = robotsTxt()
    .split("\n")
    .filter((line) => line.startsWith("Disallow: "))
    .map((line) => line.slice("Disallow: ".length));

  it("keeps crawlers off the API and every unlisted route", () => {
    // On 2026-12-02 the file was written by hand and listed 6 of the 11
    // unlisted routes. /fitness, /playbook, /marksmanship, /training, and
    // /training-plan were missing.
    expect(rules).toContain("/api/");
    for (const path of Object.keys(unlisted)) {
      expect(rules.some((rule) => covers(rule, path))).toBe(true);
      expect(rules.some((rule) => covers(rule, `${path}/anything`))).toBe(true);
    }
  });

  it("disallows no page the sitemap lists", () => {
    // "Disallow: /plan" is a prefix. It also kept crawlers off /planner.
    for (const path of sitemapRoutes()) {
      const blocking = rules.filter((rule) => covers(rule, path));
      expect(blocking, path).toEqual([]);
    }
  });

  it("applies to every crawler and names the sitemap", () => {
    const text = robotsTxt();
    expect(text.startsWith("User-agent: *\n")).toBe(true);
    expect(text).toContain("\nSitemap: https://abera.tech/sitemap.xml\n");
    expect(text.endsWith("\n")).toBe(true);
  });
});
