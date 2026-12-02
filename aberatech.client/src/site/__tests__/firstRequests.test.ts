/**
 * The entry script is sent to every visitor. site/meta.ts is part of it, so
 * whatever meta.ts imports is too.
 */

import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";

const source = (name: string) =>
  readFileSync(new URL(`../${name}`, import.meta.url), "utf8");

/** Every module a source file imports or re-exports from. */
const imported = (text: string) =>
  [...text.matchAll(/^(?:import|export)\b[^;]*?\bfrom\s+"([^"]+)"/gms)].map(
    (match) => match[1],
  );

describe("the first request addresses", () => {
  it("import nothing, so naming an address costs the entry script only the address", () => {
    expect(imported(source("firstRequests.ts"))).toEqual([]);
  });

  it("reach site/meta.ts without any feature's API client", () => {
    // On 2026-12-02 meta.ts imported ten of these from feature modules, and
    // the entry script held the fitness, alerts, and dev box clients whole.
    const fromFeatures = imported(source("meta.ts")).filter(
      (module) => module.includes("/features/") || module.includes("/hooks/"),
    );

    expect(fromFeatures).toEqual([]);
    expect(imported(source("meta.ts"))).toContain("./firstRequests");
  });
});
