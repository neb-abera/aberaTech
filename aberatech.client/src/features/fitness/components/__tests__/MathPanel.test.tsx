// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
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

  it("draws nothing without steps", () => {
    const { container } = render(<MathPanel steps={[]} />);
    expect(container.childElementCount).toBe(0);
  });
});
