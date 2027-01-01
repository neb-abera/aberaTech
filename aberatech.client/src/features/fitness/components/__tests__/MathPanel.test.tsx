// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  within,
} from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import MathPanel from "../MathPanel";

const step = {
  label: "Eaten less burned",
  expression: "1,800 − 600",
  value: "1,200 kcal",
  citationId: null,
};

describe("the arithmetic panel", () => {
  afterEach(cleanup);

  it("names itself in American spelling", () => {
    render(<MathPanel steps={[step]} />);
    screen.getByRole("button", { name: "Show the math" });
  });

  it("shows the arrow the rows around it show", () => {
    render(<MathPanel steps={[step]} />);
    const button = screen.getByRole("button", { name: "Show the math" });
    expect(button.querySelector("svg")).not.toBeNull();
  });

  // A phone draws the rows as blocks, which drops a table's own roles.
  it("states its roles, and names Gives and Source in the cell itself", () => {
    render(<MathPanel steps={[step]} />);
    fireEvent.click(screen.getByRole("button", { name: "Show the math" }));
    const table = screen.getByRole("table");
    expect(table.getAttribute("role")).toBe("table");
    const [head, row] = within(table).getAllByRole("row");
    expect(
      within(head)
        .getAllByRole("columnheader")
        .map((cell) => cell.textContent),
    ).toEqual(["Step", "With your numbers", "Gives", "Source"]);
    const cells = within(row).getAllByRole("cell");
    expect(cells.map((cell) => cell.textContent)).toEqual([
      "Eaten less burned",
      "1,800 − 600",
      "1,200 kcal",
      "n/a",
    ]);
    expect(cells.map((cell) => cell.getAttribute("data-heading"))).toEqual([
      null,
      null,
      "Gives",
      "Source",
    ]);
    for (const cell of cells) expect(cell.getAttribute("role")).toBe("cell");
  });

  it("draws nothing without steps", () => {
    const { container } = render(<MathPanel steps={[]} />);
    expect(container.childElementCount).toBe(0);
  });
});
