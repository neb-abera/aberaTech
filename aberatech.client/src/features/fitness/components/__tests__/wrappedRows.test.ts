import { describe, expect, it } from "vitest";

const sources = import.meta.glob<string>("../*.tsx", {
  query: "?raw",
  import: "default",
  eager: true,
});

/** Each opening Stack tag in the file, whole. */
function stacks(source: string): string[] {
  return source
    .split("<Stack")
    .slice(1)
    .map((rest) => {
      let depth = 0;
      for (let i = 0; i < rest.length; i += 1) {
        if (rest[i] === "{") depth += 1;
        if (rest[i] === "}") depth -= 1;
        if (rest[i] === ">" && depth === 0) return rest.slice(0, i);
      }
      return rest;
    });
}

// A Stack spaces its children with a left margin. An item that wraps keeps
// it, so the second line starts to the right of the first. useFlexGap spaces
// them with a gap. fitness.owner.spec.ts measures the rows an empty log shows.
describe("a fitness row that wraps", () => {
  it("is spaced by a gap", () => {
    expect(Object.keys(sources).length).toBeGreaterThan(40);
    const indented = Object.entries(sources).flatMap(([file, source]) =>
      stacks(source)
        .filter(
          (tag) =>
            tag.includes("flexWrap") &&
            tag.includes("spacing=") &&
            !tag.includes("useFlexGap"),
        )
        .map((tag) => `${file}: ${tag.replace(/\s+/g, " ").trim()}`),
    );
    expect(indented).toEqual([]);
  });
});
