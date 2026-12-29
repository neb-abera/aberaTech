// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import * as React from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import UnitField from "../UnitField";

afterEach(cleanup);

function Weight({
  start,
  onChange,
}: {
  start: number | null;
  onChange: (value: number | null) => void;
}) {
  const [value, setValue] = React.useState(start);
  return (
    <UnitField
      label="Weight"
      quantity="mass"
      value={value}
      onChange={(next) => {
        setValue(next);
        onChange(next);
      }}
    />
  );
}

describe("UnitField", () => {
  it("opens in the metric unit and hands back what was typed", () => {
    const onChange = vi.fn();
    render(<Weight start={74.8} onChange={onChange} />);
    const field = screen.getByLabelText("Weight (kg)") as HTMLInputElement;
    expect(field.value).toBe("74.8");
    // The switch names the unit in force, never the one it changes to.
    expect(
      screen.getByRole("button", { name: "Weight: type in lb" }).textContent,
    ).toBe("kg ⇄");
    fireEvent.change(field, { target: { value: "80" } });
    expect(onChange).toHaveBeenLastCalledWith(80);
  });

  it("switches to pounds, shows the same weight, and still hands back kilograms", () => {
    const onChange = vi.fn();
    render(<Weight start={74.8427} onChange={onChange} />);
    fireEvent.click(screen.getByRole("button", { name: "Weight: type in lb" }));
    const field = screen.getByLabelText("Weight (lb)") as HTMLInputElement;
    expect(field.value).toBe("165");
    expect(onChange).not.toHaveBeenCalled();
    fireEvent.change(field, { target: { value: "150" } });
    expect(onChange.mock.lastCall?.[0]).toBeCloseTo(68.04, 2);
  });

  it("hands back null when empty and NaN when it cannot be read", () => {
    const onChange = vi.fn();
    render(<Weight start={74.8} onChange={onChange} />);
    const field = screen.getByLabelText("Weight (kg)");
    fireEvent.change(field, { target: { value: "" } });
    expect(onChange).toHaveBeenLastCalledWith(null);
    fireEvent.change(field, { target: { value: "heavy" } });
    expect(onChange).toHaveBeenLastCalledWith(Number.NaN);
  });
});
