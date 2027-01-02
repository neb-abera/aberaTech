// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import RemoveButton from "../RemoveButton";

afterEach(cleanup);

it("says Remove, and names its row for a screen reader", () => {
  const onClick = vi.fn();
  render(<RemoveButton row="the scan of 2030-01-31" onClick={onClick} />);

  const button = screen.getByRole("button", {
    name: "Remove the scan of 2030-01-31",
  });
  expect(button.textContent).toBe("Remove");
  fireEvent.click(button);
  expect(onClick).toHaveBeenCalledOnce();
});
