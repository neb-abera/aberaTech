// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import type { Summary } from "../../core/api";
import TrainingPacesCard from "../TrainingPacesCard";

afterEach(cleanup);

const summary = (treadmillGradePercent: number | null) =>
  ({
    settings: { startVdot: 38, treadmillGradePercent },
    trainingPaces: [
      {
        zone: "E",
        name: "Easy",
        purpose: "aerobic base",
        fastSecPerKm: 366,
        slowSecPerKm: 437,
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
    screen.getByText(/7\.6 to 9 km\/h/);
    screen.getByText(/treadmill speed at 2% incline/);
    cleanup();

    render(<TrainingPacesCard summary={summary(0)} />);
    expect(screen.getByText(/8\.2 to 9\.8 km\/h/)).toBeTruthy();
    screen.getByText(/treadmill speed at 0% incline/);
  });
});
