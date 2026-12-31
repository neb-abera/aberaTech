// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import PlanResearchCard, { NOTION_PAGE, TOPICS } from "../PlanResearchCard";

afterEach(cleanup);

describe("PlanResearchCard", () => {
  it("says the books were not read and names his plan", () => {
    render(<PlanResearchCard />);
    expect(screen.getByText(/The books themselves were not read/)).toBeTruthy();
    expect(
      screen.getByText(/1,500 m to 2-mile plan, at the top of this tab/),
    ).toBeTruthy();
    // He is on the plan. No line sends him to a build before it.
    expect(document.body.textContent).not.toMatch(/build to|mileage build/i);
    expect(JSON.stringify(TOPICS)).not.toMatch(/build to|mileage build/i);
  });

  it("links the Notion page", () => {
    render(<PlanResearchCard />);
    const link = screen.getByRole("link", {
      name: "Open the full notes in Notion",
    });
    expect(link.getAttribute("href")).toBe(NOTION_PAGE);
  });

  it("starts every section closed", () => {
    render(<PlanResearchCard />);
    const buttons = TOPICS.map((t) =>
      screen.getByRole("button", {
        name: new RegExp(t.title.replace(/[(),:]/g, ".")),
      }),
    );
    for (const b of buttons) {
      expect(b.getAttribute("aria-expanded")).toBe("false");
    }
  });

  it("says how every topic's notes were taken", () => {
    for (const topic of TOPICS) {
      expect(topic.how).toMatch(/^(Read|Heard|Comparison|Pages)/);
      expect(topic.points.length).toBeGreaterThan(0);
    }
  });

  it("opens a topic to its notes and linked sources", () => {
    render(<PlanResearchCard />);
    fireEvent.click(
      screen.getByRole("button", { name: /Daniels: 1,500 m to 2-mile plan/ }),
    );
    expect(screen.getByText(/two easy \(E\) days between them/)).toBeTruthy();
    const preview = screen.getByRole("link", {
      name: "Daniels' Running Formula, 4th ed. (2021), preview",
    });
    expect(preview.getAttribute("href")).toBe(
      "https://books.google.com/books?id=lSwOEAAAQBAJ",
    );
  });

  it("lists the pages to check in the books", () => {
    render(<PlanResearchCard />);
    fireEvent.click(
      screen.getByRole("button", { name: /Check in your books/ }),
    );
    expect(screen.getByText(/Table 12\.1, weeks 9 to 20/)).toBeTruthy();
  });
});
