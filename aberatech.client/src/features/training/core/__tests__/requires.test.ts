import { describe, expect, it } from "vitest";
import {
  documentKeyOf,
  emptyTraining,
  normalizeTraining,
  type Solves,
  toggleItem,
  unitStates,
} from "../progress";
import {
  activate,
  basePath,
  labelOf,
  type Syllabus,
  type Track,
  trainingSyllabus,
} from "../syllabus";

const lesson = (id: string) => ({
  id: `${id}-l`,
  title: id,
  items: [
    {
      id: `${id}-i`,
      kind: "read" as const,
      system: "book",
      title: id,
      what: "Read the chapter and work its exercises.",
      minutes: 30,
      record: "manual" as const,
    },
  ],
});

const unit = (id: string, requires?: string[], track: Track = "math") => ({
  id,
  phase: 1,
  track,
  title: id,
  lessons: [lesson(id)],
  ...(requires ? { requires } : {}),
});

/** Calculus III and linear algebra open together, proofs after both. */
const graph: Syllabus = {
  source: "test",
  builtOn: "2026-12-10",
  base: "/math-degree",
  documentKey: "math-degree",
  judges: false,
  trackLabels: { programming: "Physics and programming" },
  codeforcesHandle: "",
  phases: [],
  systems: [{ id: "book", name: "Book", url: "", for: "", records: "" }],
  units: [
    unit("linear", []),
    unit("calc3", []),
    unit("proof", ["linear", "calc3"]),
    unit("physics", [], "programming"),
  ],
};

const none: Solves = { codeforces: null, atcoder: null };

describe("units with prerequisites", () => {
  const now = new Date("2026-12-10T12:00:00Z");

  it("opens every unit whose prerequisites are finished, in any track", () => {
    const states = unitStates(emptyTraining(graph), none, now, graph);
    expect(states.get("linear")?.state).toBe("open");
    expect(states.get("calc3")?.state).toBe("open");
    expect(states.get("physics")?.state).toBe("open");
    expect(states.get("proof")).toMatchObject({
      state: "waiting",
      after: { id: "linear" },
    });
  });

  it("waits on the first unfinished prerequisite, then opens", () => {
    let document = toggleItem(emptyTraining(graph), "linear-i", now);
    expect(unitStates(document, none, now, graph).get("proof")).toMatchObject({
      state: "waiting",
      after: { id: "calc3" },
    });
    document = toggleItem(document, "calc3-i", now);
    expect(unitStates(document, none, now, graph).get("proof")?.state).toBe(
      "open",
    );
  });

  it("keeps the track order where a unit names no prerequisites", () => {
    const states = unitStates(
      emptyTraining(trainingSyllabus),
      none,
      now,
      trainingSyllabus,
    );
    const waiting = [...states.values()].filter(
      (state) => state.state === "waiting",
    );
    expect(waiting.length).toBeGreaterThan(10);
  });
});

describe("a second syllabus", () => {
  it("names its own page, document, and track labels", () => {
    expect(basePath(graph)).toBe("/math-degree");
    expect(documentKeyOf(graph)).toBe("math-degree");
    expect(labelOf("programming", graph)).toBe("Physics and programming");
    expect(labelOf("math", graph)).toBe("Math");
    expect(basePath(trainingSyllabus)).toBe("/training");
    expect(documentKeyOf(trainingSyllabus)).toBe("training");
  });

  it("is the default for the core once activated", () => {
    activate(graph);
    try {
      expect(basePath()).toBe("/math-degree");
    } finally {
      activate(trainingSyllabus);
    }
    expect(basePath()).toBe("/training");
  });

  it("keeps the books he ticked and drops anything malformed", () => {
    const document = normalizeTraining(
      { library: { abbott: "2026-12-10T12:00:00Z", junk: 4, bad: "no" } },
      graph,
    );
    expect(document.library).toEqual({ abbott: "2026-12-10T12:00:00Z" });
    expect(normalizeTraining(null, graph).library).toEqual({});
  });
});
