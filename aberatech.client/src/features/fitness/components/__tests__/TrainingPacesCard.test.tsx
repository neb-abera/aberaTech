// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { pacesSummary } from "../../core/__tests__/paces.fixture";
import type { Summary } from "../../core/api";
import TrainingPacesCard from "../TrainingPacesCard";

afterEach(cleanup);

const summary = (
  treadmillGradePercent: number | null,
  ltSecondsPerKm: number | null = null,
) =>
  ({
    settings: { startVdot: 38, treadmillGradePercent, ltSecondsPerKm },
    trainingPaces: [
      {
        zone: "E",
        name: "Easy",
        purpose: "aerobic base",
        fastSecPerKm: 366,
        slowSecPerKm: 437,
      },
      {
        zone: "Mod",
        name: "Moderate",
        purpose: "steady runs",
        fastSecPerKm: 382,
        slowSecPerKm: 389,
      },
    ],
  }) as unknown as Summary;

describe("TrainingPacesCard", () => {
  it("gives belt speeds at 1% when no incline is saved", () => {
    render(<TrainingPacesCard summary={summary(null)} />);
    // The pace stays the flat one. The belt runs 1.045 times slower.
    screen.getByText(/7:17\/km to 6:06\/km/);
    screen.getByText(/7\.9 to 9\.4 km\/h/);
    screen.getByText(/treadmill speed at 1% incline/);
  });

  it("follows the saved incline, 0% included", () => {
    render(<TrainingPacesCard summary={summary(2)} />);
    screen.getByText(/7\.6 to 9\.0 km\/h/);
    screen.getByText(/treadmill speed at 2% incline/);
    cleanup();

    render(<TrainingPacesCard summary={summary(0)} />);
    expect(screen.getByText(/8\.2 to 9\.8 km\/h/)).toBeTruthy();
    screen.getByText(/treadmill speed at 0% incline/);
  });

  it("lists the Mod pace the server sends, with its treadmill speed", () => {
    // Neb, 2026-12-31: "add the MOD pace ... on the plan and calculator
    // portions, and add my lactate threshold pace also".
    render(<TrainingPacesCard summary={summary(1)} />);
    const line = screen.getByText("Mod · Moderate:").closest("p");
    expect(line?.textContent).toContain("6:29/km to 6:22/km");
    expect(line?.textContent).toContain("8.9 to 9.0 km/h");
  });

  it("gives his logged LT pace with its treadmill speed at the saved incline", () => {
    render(<TrainingPacesCard summary={summary(1, 340)} />);
    const line = screen.getByText("LT · Lactate threshold:").closest("p");
    expect(line?.textContent).toContain("5:40/km");
    expect(line?.textContent).toContain("10.1 km/h");
    expect(line?.textContent).toContain(
      "the pace you logged from your test, on the Data tab",
    );
    cleanup();

    render(<TrainingPacesCard summary={summary(0, 340)} />);
    expect(
      screen.getByText("LT · Lactate threshold:").closest("p")?.textContent,
    ).toContain("10.6 km/h");
  });

  it("leaves the LT line out when no LT pace is logged", () => {
    render(<TrainingPacesCard summary={summary(1)} />);
    expect(screen.queryByText("LT · Lactate threshold:")).toBe(null);
  });

  it("draws nothing when the server sends no bands, a logged LT pace included", () => {
    const { container } = render(
      <TrainingPacesCard summary={pacesSummary(306, [])} />,
    );
    expect(container.textContent).toBe("");
  });

  it("lists LT directly after T, in Daniels' order, whatever order the server sends", () => {
    // Neb, 2026-12-31: "LT pace isn't in a spot that makes sense". It was
    // the last line, under R.
    const { container } = render(
      <TrainingPacesCard summary={pacesSummary(306)} />,
    );
    expect(
      [...container.querySelectorAll("p strong")].map((s) => s.textContent),
    ).toEqual([
      "E · Easy:",
      "Mod · Moderate:",
      "M · Marathon:",
      "T · Threshold:",
      "LT · Lactate threshold:",
      "I · Interval:",
      "R · Repetition:",
    ]);
  });

  it("says where the LT pace falls against the T band", () => {
    const line = (lt: number) => {
      cleanup();
      render(<TrainingPacesCard summary={pacesSummary(lt)} />);
      return screen.getByText("LT · Lactate threshold:").closest("p")
        ?.textContent;
    };
    expect(line(306)).toContain(
      "the pace you logged from your test, on the Data tab, 6 s per km slower than your T band",
    );
    expect(line(293)).toContain("on the Data tab, inside your T band");
    expect(line(278)).toContain(
      "on the Data tab, 8 s per km faster than your T band",
    );
  });
});
