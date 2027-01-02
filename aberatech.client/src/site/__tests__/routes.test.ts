/**
 * That every page can be found without knowing its address.
 *
 * /fitness shipped as a route nothing linked to: reachable, public, and
 * invisible unless you already knew it was there. These tests make that state
 * a failing build rather than something noticed months later.
 */
import { describe, expect, it } from "vitest";
import { routes, structural, unlisted } from "../routes";
import {
  type Entry,
  guides,
  notInBar,
  ownerPages,
  ownerStudies,
  projects,
} from "../sections";

const internal = (entries: Entry[]) =>
  entries.filter((entry) => !entry.external).map((entry) => entry.to);

const linked = new Set([
  ...structural,
  ...internal(guides),
  ...internal(projects),
]);

const paths = routes.map((route) => route.path);

describe("every page the app serves", () => {
  it("is linked from the navigation, or says in one place why it is not", () => {
    const orphans = paths.filter(
      (path) => !linked.has(path) && !(path in unlisted),
    );

    // Named rather than counted: the failure should say which page, and the
    // fix is either an entry in sections.ts or a reason in routes.ts.
    expect(orphans).toEqual([]);
  });

  it("appears exactly once", () => {
    expect(new Set(paths).size).toBe(paths.length);
  });
});

describe("the navigation", () => {
  it("never links a page that does not exist", () => {
    const served = new Set(paths);
    const broken = [...internal(guides), ...internal(projects)].filter(
      (to) => !served.has(to),
    );

    expect(broken).toEqual([]);
  });

  it("keeps the fitness console out of Projects, where a visitor cannot use it", () => {
    expect(internal(projects)).not.toContain("/fitness");
    expect(ownerPages.map((page) => page.to)).toContain("/fitness");
  });
});

describe("what a visitor is shown", () => {
  // Neb's list, 2 January 2027. A page joins it when he says so.
  it("is two guides and two projects", () => {
    expect(guides.map((entry) => entry.to)).toEqual([
      "/transition",
      "/technical",
    ]);
    expect(projects.map((entry) => entry.to)).toEqual([
      "/dates",
      "https://facewoof.abera.tech",
    ]);
  });

  it("gives a guide the time it covers under the title, and no description", () => {
    for (const guide of guides) {
      expect(guide.blurb, guide.to).toMatch(/^~\d+( to \d+)? (months|years)$/);
    }
  });

  it("leaves the owner his studies, in the menu and out of search", () => {
    for (const { to } of ownerStudies) {
      expect(ownerPages.map((page) => page.to)).toContain(to);
      expect(to in unlisted, to).toBe(true);
    }
  });
});

describe("the unlisted routes", () => {
  it("name pages that are actually served", () => {
    const served = new Set(paths);

    for (const path of Object.keys(unlisted)) {
      expect(served.has(path)).toBe(true);
    }
  });

  it("give a reason rather than an empty excuse", () => {
    for (const [path, reason] of Object.entries(unlisted)) {
      expect(reason.length, `${path} has no reason`).toBeGreaterThan(20);
    }
  });

  it("do not also appear in the navigation", () => {
    for (const path of Object.keys(unlisted)) {
      expect(linked.has(path)).toBe(false);
    }
  });
});

describe("the app bar", () => {
  const inBar = new Set(ownerPages.map((page) => page.to));

  it("holds every page or says why it does not", () => {
    // A page reached only from /projects and the footer is a page its user
    // asks how to find. /dates was one, on 2026-10-01.
    const undecided = paths.filter(
      (path) =>
        !structural.includes(path) &&
        !internal(guides).includes(path) &&
        !inBar.has(path) &&
        !(path in notInBar),
    );

    expect(undecided).toEqual([]);
  });

  it("carries the owner's pages, /dates among them", () => {
    expect([...inBar]).toEqual(
      expect.arrayContaining([
        "/fitness",
        "/links",
        "/plan",
        "/devbox",
        "/alerts",
        "/dates",
        "/network",
        "/playbook",
        "/marksmanship",
        "/training",
        "/math-degree",
      ]),
    );
  });

  it("lists each owner page once, and under a page that is in the menu", () => {
    expect(inBar.size).toBe(ownerPages.length);
    for (const page of ownerPages) {
      if (page.under) expect(inBar.has(page.under), page.to).toBe(true);
    }
  });

  it("names only served pages, each decided once", () => {
    const served = new Set(paths);
    for (const path of [...inBar, ...Object.keys(notInBar)]) {
      expect(served.has(path), path).toBe(true);
      expect(inBar.has(path) && path in notInBar, path).toBe(false);
    }
    for (const [path, reason] of Object.entries(notInBar)) {
      expect(reason.length, `${path} has no reason`).toBeGreaterThan(20);
    }
  });
});
