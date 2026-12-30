// @vitest-environment jsdom
/** A heading's meaning: what shows it, what keeps it, and what hides it. */

import {
  act,
  cleanup,
  fireEvent,
  render,
  screen,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import PaceTable, { columnMeanings } from "../PaceTable";

const meanings = columnMeanings({
  rows: [],
  race: null,
  vdot: null,
  nowVdot: null,
  basis: null,
});

/** In steps, so a close that starts partway through also finishes. */
const wait = (ms: number) => {
  for (let passed = 0; passed < ms; passed += 100) {
    act(() => vi.advanceTimersByTime(100));
  }
};
const shown = () => screen.queryByRole("tooltip")?.textContent ?? null;

describe("PaceTable headings", () => {
  beforeEach(() => {
    vi.useFakeTimers();
    render(<PaceTable rows={[]} meanings={meanings} />);
  });
  afterEach(() => {
    cleanup();
    vi.useRealTimers();
  });

  const info = () => screen.getByRole("button", { name: "What Gap means" });

  it("keeps the meaning a hover opened when the mouse then clicks", () => {
    fireEvent.mouseOver(info());
    wait(500);
    expect(shown()).toBe(meanings.Gap);

    fireEvent.click(info());
    wait(1000);
    expect(shown()).toBe(meanings.Gap);

    fireEvent.mouseLeave(info());
    wait(1000);
    expect(shown()).toBeNull();
  });

  it("keeps the meaning after a tap until a tap elsewhere", () => {
    // MUI closes a touched tooltip 1.5 s after the finger lifts.
    fireEvent.touchStart(info());
    fireEvent.touchEnd(info());
    fireEvent.click(info());
    wait(5000);
    expect(shown()).toBe(meanings.Gap);

    fireEvent.click(document.body);
    wait(1000);
    expect(shown()).toBeNull();
  });

  it("shows the meaning on keyboard focus, and Escape or leaving hides it", () => {
    act(() => info().focus());
    wait(500);
    expect(shown()).toBe(meanings.Gap);
    fireEvent.keyDown(document, { key: "Escape" });
    wait(1000);
    expect(shown()).toBeNull();

    // Enter on the focused button is a click.
    fireEvent.click(info());
    wait(1000);
    expect(shown()).toBe(meanings.Gap);
    act(() => info().blur());
    wait(1000);
    expect(shown()).toBeNull();
  });
});
