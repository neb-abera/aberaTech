import { describe, expect, it } from "vitest";
import { PACE_DISTANCES } from "../paceTable";

describe("PACE_DISTANCES", () => {
  it("runs shortest first", () => {
    const meters = PACE_DISTANCES.map((d) => d.meters);
    expect(meters).toEqual([...meters].sort((a, b) => a - b));
  });

  // The Race paces table reads the 1,500 m and the 3,200 m, so the site's one
  // distance list holds them, and the Pace calculator shows them too.
  it("holds the 1,500 m and the 3,200 m in distance order", () => {
    const labels = PACE_DISTANCES.map((d) => d.label);
    expect(labels[labels.indexOf("1,500 m") - 1]).toBe("1,200 m");
    expect(labels[labels.indexOf("3,200 m") + 1]).toBe("2 mile");
    expect(PACE_DISTANCES.find((d) => d.label === "1,500 m")?.meters).toBe(
      1500,
    );
    expect(PACE_DISTANCES.find((d) => d.label === "3,200 m")?.meters).toBe(
      3200,
    );
  });
});
