// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  within,
} from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import type { Summary } from "../../core/api";
import BuildWeekCard from "../BuildWeekCard";

afterEach(cleanup);

const KM_PER_MILE = 1.609344;

function summary(anchor: Partial<NonNullable<Summary["anchor"]>> | null) {
  return {
    settings: { startVdot: 37 },
    measuredDose: { runningHours: 3.5 },
    trainingPaces: [
      {
        zone: "E",
        name: "Easy",
        purpose: "",
        fastSecPerKm: 600 / KM_PER_MILE,
        slowSecPerKm: 660 / KM_PER_MILE,
      },
    ],
    anchor: anchor
      ? {
          vdot: 41,
          on: "2026-11-26",
          kind: "Recording",
          name: "Turkey Trot 5K",
          distanceMeters: 5000,
          seconds: 1380,
          altitudeMeters: 20,
          floor: false,
          why: "",
          link: "https://intervals.icu/activities/i1",
          ...anchor,
        }
      : null,
  } as unknown as Summary;
}

describe("BuildWeekCard", () => {
  it("estimates the week from logged hours and lays out Daniels' phase I week", () => {
    render(<BuildWeekCard summary={summary({})} />);
    expect(
      (screen.getByLabelText("Distance a week now (km)") as HTMLInputElement)
        .value,
    ).toBe("32");
    fireEvent.click(screen.getByRole("button", { name: /^This week: / }));
    const week = screen.getByRole("table", { name: "This week" });
    const rows = within(week).getAllByRole("row");
    expect(rows).toHaveLength(8);
    expect(rows[1].textContent).toContain("Long (L) run");
    expect(rows[1].textContent).toContain("9.6");
    expect(rows[2].textContent).toContain("8 strides (ST)");
    expect(rows[2].textContent).toContain("5.6");
    expect(rows[4].textContent).toContain("No running");
  });

  it("names the race behind the paces and links it", () => {
    render(<BuildWeekCard summary={summary({})} />);
    expect(
      screen.getByText(/Turkey Trot 5K, a recorded run, on Thu, Nov 26, 2026/),
    ).toBeTruthy();
    expect(
      screen
        .getByRole("link", { name: "Open the run in the log" })
        .getAttribute("href"),
    ).toBe("https://intervals.icu/activities/i1");
  });

  it("starts every section closed", () => {
    render(<BuildWeekCard summary={summary({})} />);
    const buttons = screen
      .getAllByRole("button")
      .filter((b) => b.hasAttribute("aria-expanded"));
    expect(buttons.map((b) => b.getAttribute("aria-expanded"))).toEqual([
      "false",
      "false",
      "false",
      "false",
    ]);
  });

  it("shows the climb to 72 and 97 km", () => {
    render(<BuildWeekCard summary={summary({})} />);
    fireEvent.click(screen.getByRole("button", { name: /The climb/ }));
    const climb = screen.getByRole("table", { name: "The climb" });
    expect(
      within(climb).getByText("Ready for Daniels' 72 km (45 miles) plan"),
    ).toBeTruthy();
    expect(
      within(climb).getByText("Ready for Daniels' 97 km (60 miles) plan"),
    ).toBeTruthy();
  });

  it("says when a number is out of range, and names no USMA workout", () => {
    render(<BuildWeekCard summary={summary(null)} />);
    fireEvent.change(screen.getByLabelText("Runs a week"), {
      target: { value: "9" },
    });
    expect(screen.getByText("Runs a week: 3 to 7.")).toBeTruthy();
    expect(document.body.textContent).not.toMatch(/USMA|800s|ladder/i);
    expect(screen.getByText(/No race or test is on file/)).toBeTruthy();
  });

  it("prints every pace and distance in metric", () => {
    render(<BuildWeekCard summary={summary({})} />);
    for (const button of screen.getAllByRole("button")) {
      if (button.getAttribute("aria-expanded") === "false") {
        fireEvent.click(button);
      }
    }
    const text = document.body.textContent ?? "";
    expect(text).toContain("/km");
    expect(text).toContain("The climb to 72 and 97 km");
    expect(text).not.toMatch(/\/mi\b|\d mi\b|miles a week/);
  });

  it("takes the week in miles when asked and keeps the same distance", () => {
    render(<BuildWeekCard summary={summary({})} />);
    fireEvent.click(
      screen.getByRole("button", {
        name: "Distance a week now: type in miles",
      }),
    );
    const field = screen.getByLabelText(
      "Distance a week now (miles)",
    ) as HTMLInputElement;
    expect(field.value).toBe("19.9");
    fireEvent.change(field, { target: { value: "25" } });
    expect(screen.getByText(/This week: 40.2 km on 5 runs/)).toBeTruthy();
  });

  it("resets to the logged week after changes", () => {
    render(<BuildWeekCard summary={summary({})} />);
    const reset = screen.getByRole("button", {
      name: "Reset to my logged week",
    });
    expect((reset as HTMLButtonElement).disabled).toBe(true);
    fireEvent.change(screen.getByLabelText("Distance a week now (km)"), {
      target: { value: "56" },
    });
    expect((reset as HTMLButtonElement).disabled).toBe(false);
    fireEvent.click(reset);
    expect(
      (screen.getByLabelText("Distance a week now (km)") as HTMLInputElement)
        .value,
    ).toBe("32");
  });
});
