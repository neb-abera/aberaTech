// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import type { Fit, Prediction } from "../../core/api";
import FitCard from "../FitCard";

afterEach(cleanup);

const fit: Fit = {
  startVdot: 38,
  ratePerMonth: 0.0692,
  rateLow: 0.0325,
  rateHigh: 0.1061,
  responsiveness: 1.01,
  responsivenessLow: 0.75,
  responsivenessHigh: 1.26,
  residualSd: 2,
  rSquared: 0,
  observations: 1,
  dataWeight: 0,
  steps: [],
  timeTrials: 1,
  ratePrior: { priorMean: 0.0676, priorSd: 0.03, moved: false },
  responsivenessPrior: { priorMean: 1, priorSd: 0.2, moved: false },
  evidence: {
    since: "2026-12-03",
    startTest: "5 mile time trial",
    why: "The evidence starts at your 5 mile time trial of 2026-12-03.",
    breakDays: 14,
    tests: [
      {
        date: "2026-12-03",
        name: "5 mile time trial",
        distanceMeters: 8046.72,
        seconds: 2491,
        altitudeMeters: 15,
        vdot: 38.0,
      },
    ],
    months: [
      {
        month: "2026-11",
        runs: 14,
        counts: false,
        why: "before your 5 mile time trial of 2026-12-03",
      },
      {
        month: "2026-12",
        runs: 4,
        counts: true,
        why: "3 of 4 days with a run are on or after the start test",
      },
    ],
  },
};

const prediction = (f: Fit) =>
  ({
    fit: f,
    realityCheck: {
      measuredPacePercent: null,
      measuredOverDays: 0,
      modelPacePercentNext90Days: 1,
    },
  }) as unknown as Prediction;

describe("FitCard", () => {
  it("says plainly when the data has not moved a parameter, with the numbers", () => {
    render(<FitCard prediction={prediction(fit)} />);

    expect(
      screen.getByText(
        /Your data has not yet moved your responsiveness from the average: 1.01 times the reference athlete \(0.75 to 1.26\), against a starting belief of 1.00 ± 0.20/,
      ),
    ).toBeTruthy();
    expect(
      screen.getByText(/1 observation, 1 of them races or time trials/),
    ).toBeTruthy();
    expect(
      screen.getByText(
        "The evidence starts at your 5 mile time trial of 2026-12-03.",
      ),
    ).toBeTruthy();
    expect(screen.getByText("Which months count (1 of 2)")).toBeTruthy();
    expect(screen.getByText("41:31")).toBeTruthy();
  });

  it("states a moved parameter without the average caveat", () => {
    render(
      <FitCard
        prediction={prediction({
          ...fit,
          responsiveness: 1.55,
          responsivenessPrior: { priorMean: 1, priorSd: 0.5, moved: true },
        })}
      />,
    );

    expect(
      screen.getByText(
        /Your responsiveness is 1.55 times the reference athlete/,
      ),
    ).toBeTruthy();
    expect(screen.queryByText(/not yet moved your responsiveness/)).toBeNull();
  });
});
