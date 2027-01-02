// @vitest-environment jsdom
import { cleanup, render } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import SiteTheme from "../../../../test/SiteTheme";
import { VolumeChart } from "../charts";

afterEach(cleanup);

/** Invented weeks, each with the Monday it starts on. */
const weeks = (starts: string[]) =>
  starts.map((weekStart) => ({ weekStart, minutes: 60 }));

const dates = (starts: string[]) => {
  const view = render(<VolumeChart weeks={weeks(starts)} />, {
    wrapper: SiteTheme,
  });
  return [...view.container.querySelectorAll("text")]
    .map((text) => text.textContent ?? "")
    .filter((said) => /^\d\d-\d\d$/.test(said));
};

describe("VolumeChart", () => {
  it("dates its first and last week", () => {
    expect(dates(["2030-01-07", "2030-01-14", "2030-01-21"])).toEqual([
      "01-07",
      "01-21",
    ]);
  });

  it("dates a single week once", () => {
    expect(dates(["2030-01-07"])).toEqual(["01-07"]);
  });
});
