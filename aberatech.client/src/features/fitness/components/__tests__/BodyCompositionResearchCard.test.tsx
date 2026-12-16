// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import type { BodyReport } from "../../core/api";
import BodyCompositionResearchCard, {
  ATHLETES,
  leanMassPoints,
  NOTION_PAGE,
  topicsFor,
  youRows,
} from "../BodyCompositionResearchCard";

afterEach(cleanup);

const body = (bodyFatPercent: number | null, weightKg = 77.1): BodyReport => ({
  points: [
    {
      date: "2026-12-14",
      weightKg,
      bodyFatPercent,
      leanMassKg: null,
    },
  ],
  latestBodyFatPercent: bodyFatPercent,
  latestLeanMassKg: null,
  cohortRateByBodyFat: null,
  cohortRateByLeanMass: null,
});

describe("youRows", () => {
  it("matches the Notion page at 170 lb and 18% estimated", () => {
    const [now, target] = youRows(body(null));
    expect(now.label).toMatch(/estimated/);
    expect(Math.round(now.leanKg * 2.20462)).toBe(139);
    expect(now.ffmi.toFixed(1)).toBe("20.8");
    expect(target.bodyFat.toFixed(1)).toBe("12.9");
  });

  it("uses a logged reading over the estimate", () => {
    const [now] = youRows(body(14));
    expect(now.label).toBe("You now");
    expect(now.bodyFat).toBe(14);
  });
});

describe("BodyCompositionResearchCard", () => {
  it("shows every athlete row with its source link", () => {
    render(<BodyCompositionResearchCard body={body(null)} />);
    for (const row of ATHLETES) {
      expect(screen.getByText(row.group)).toBeTruthy();
      expect(
        screen
          .getByRole("link", { name: row.source.label })
          .getAttribute("href"),
      ).toBe(row.source.url);
    }
  });

  it("links the Notion page", () => {
    render(<BodyCompositionResearchCard />);
    expect(
      screen
        .getByRole("link", { name: "Open the full research in Notion" })
        .getAttribute("href"),
    ).toBe(NOTION_PAGE);
  });

  it("opens a topic to its notes", () => {
    render(<BodyCompositionResearchCard />);
    fireEvent.click(screen.getByRole("button", { name: /How low is too low/ }));
    expect(screen.getByText(/sets no body fat cutoff/)).toBeTruthy();
  });
});

describe("leanMassPoints", () => {
  it("works protein and energy availability from the DXA lean mass", () => {
    // 16 Dec 2026 DXA: 173.4 lb at 26.6% body fat is 57.7 kg of lean mass.
    const lines = leanMassPoints(57.73);
    expect(lines.protein).toContain("133 to 179 g a day");
    expect(lines.protein).toContain("57.7 kg");
    expect(lines.energyAvailability).toContain("÷ 57.7 kg = 21 kcal/kg");
  });

  it("puts both lines in the cut topic and leaves no stand-in", () => {
    const topics = topicsFor(57.73);
    const cut = topics.find((t) => t.title === "How fast to lose, and protein");
    expect(cut?.points.some((p) => p.includes("133 to 179 g"))).toBe(true);
    for (const topic of topics) {
      for (const point of topic.points) expect(point).not.toMatch(/^\{/);
    }
  });
});
