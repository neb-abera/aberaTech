// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeAll, describe, expect, it } from "vitest";
import HoverReadout, { monthsFromNow } from "../HoverReadout";

beforeAll(() => {
  // jsdom lays nothing out, so the screen and the viewBox are the same.
  Object.defineProperty(SVGElement.prototype, "getScreenCTM", {
    configurable: true,
    value: () => ({
      inverse: () => ({ a: 1, b: 0, c: 0, d: 1, e: 0, f: 0 }),
    }),
  });
});

afterEach(cleanup);

function chart(axis?: "x" | "y" | "xy") {
  const { container } = render(
    <svg viewBox="0 0 400 200" aria-label="chart">
      <title>chart</title>
      <HoverReadout
        axis={axis}
        width={400}
        left={0}
        top={0}
        right={400}
        bottom={200}
        points={[
          { x: 50, y: 150, lines: ["Mar 2027", "VDOT 44.9"] },
          { x: 300, y: 40, lines: ["Dec 2028", "VDOT 54.7"] },
        ]}
      />
    </svg>,
  );
  return container.querySelector('rect[fill="transparent"]') as Element;
}

describe("HoverReadout", () => {
  it("shows nothing until the pointer is over the plot", () => {
    chart();
    expect(screen.queryByTestId("hover-readout")).toBeNull();
  });

  it("shows the exact values of the point nearest the pointer", () => {
    const area = chart();
    fireEvent.pointerMove(area, { clientX: 280, clientY: 190 });
    expect(screen.getByText("Dec 2028")).toBeTruthy();
    expect(screen.getByText("VDOT 54.7")).toBeTruthy();
    fireEvent.pointerLeave(area);
    expect(screen.queryByTestId("hover-readout")).toBeNull();
  });

  it("answers a touch as well as a hover", () => {
    fireEvent.pointerDown(chart(), { clientX: 60, clientY: 10 });
    expect(screen.getByText("VDOT 44.9")).toBeTruthy();
  });

  // iOS sends pointerleave as the finger lifts, right after pointerup.
  it("keeps a tapped value after the finger lifts, until a tap elsewhere", () => {
    const area = chart();
    const touch = { clientX: 60, clientY: 10, pointerType: "touch" };
    fireEvent.pointerDown(area, touch);
    fireEvent.pointerUp(area, touch);
    fireEvent.pointerLeave(area, touch);
    expect(screen.getByText("VDOT 44.9")).toBeTruthy();

    fireEvent.pointerDown(area, { ...touch, clientX: 280 });
    expect(screen.getByText("VDOT 54.7")).toBeTruthy();

    fireEvent.pointerDown(document.body, { pointerType: "touch" });
    expect(screen.queryByTestId("hover-readout")).toBeNull();
  });

  it("drops the value when the touch becomes a scroll", () => {
    const area = chart();
    const touch = { clientX: 60, clientY: 10, pointerType: "touch" };
    fireEvent.pointerDown(area, touch);
    fireEvent.pointerCancel(area, touch);
    fireEvent.pointerLeave(area, touch);
    expect(screen.queryByTestId("hover-readout")).toBeNull();
  });

  it("picks by height for rows of bars", () => {
    fireEvent.pointerMove(chart("y"), { clientX: 60, clientY: 45 });
    expect(screen.getByText("VDOT 54.7")).toBeTruthy();
  });
});

describe("monthsFromNow", () => {
  it("names the month and how far away it is", () => {
    const today = new Date(2026, 11, 14);
    expect(monthsFromNow(0, today)).toBe("Dec 2026 (today)");
    expect(monthsFromNow(3, today)).toBe("Mar 2027 (+3.0 months)");
  });
});
