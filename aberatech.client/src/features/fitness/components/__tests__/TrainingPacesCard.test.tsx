// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { pacesSummary } from "../../core/__tests__/paces.fixture";
import type { Summary } from "../../core/api";
import TrainingPacesCard from "../TrainingPacesCard";

afterEach(cleanup);

/** The fixture's invented bands at an incline, with a logged LT pace or none. */
function summary(
  treadmillGradePercent: number | null,
  ltSecondsPerKm: number | null = null,
): Summary {
  const paces = pacesSummary(ltSecondsPerKm);
  return {
    ...paces,
    settings: { ...paces.settings, treadmillGradePercent },
  };
}

describe("TrainingPacesCard", () => {
  it("gives belt speeds at 1% when no incline is saved", () => {
    render(<TrainingPacesCard summary={summary(null)} />);
    // The pace stays the flat one. The belt runs 1.045 times slower.
    screen.getByText(/5:40\/km to 6:40\/km/);
    screen.getByText(/10\.1 to 8\.6 km\/h/);
    screen.getByText(/treadmill speed at 1% incline/);
  });

  it("follows the saved incline, 0% included", () => {
    render(<TrainingPacesCard summary={summary(2)} />);
    screen.getByText(/9\.7 to 8\.3 km\/h/);
    screen.getByText(/treadmill speed at 2% incline/);
    cleanup();

    render(<TrainingPacesCard summary={summary(0)} />);
    expect(screen.getByText(/10\.6 to 9\.0 km\/h/)).toBeTruthy();
    screen.getByText(/treadmill speed at 0% incline/);
  });

  it("reads each band faster end first, in min per km and in km/h", () => {
    // Daniels prints a band faster pace first (Daniels' Running Formula, 4th
    // edition, Table 5.2, page 80). The card read slower end first until
    // 31 December 2026.
    const { container } = render(<TrainingPacesCard summary={summary(1)} />);
    const bands = [...container.querySelectorAll("p")].flatMap((line) => {
      const found = line.textContent?.match(
        /(\d+):(\d\d)\/km to (\d+):(\d\d)\/km · ([\d.]+) to ([\d.]+) km\/h/,
      );
      return found ? [found.slice(1).map(Number)] : [];
    });
    expect(bands).toHaveLength(6);
    for (const [min, sec, toMin, toSec, kmh, toKmh] of bands) {
      expect(min * 60 + sec).toBeLessThan(toMin * 60 + toSec);
      expect(kmh).toBeGreaterThan(toKmh);
    }
  });

  it("lists the Mod pace the server sends, with its treadmill speed", () => {
    // Neb, 2026-12-31: "add the MOD pace ... on the plan and calculator
    // portions, and add my lactate threshold pace also".
    render(<TrainingPacesCard summary={summary(1)} />);
    const line = screen.getByText("Mod · Moderate:").closest("p");
    expect(line?.textContent).toContain("5:50/km to 5:56/km");
    expect(line?.textContent).toContain("9.8 to 9.7 km/h");
  });

  it("gives his logged LT pace with its treadmill speed at the saved incline", () => {
    render(<TrainingPacesCard summary={summary(1, 306)} />);
    const line = screen.getByText("LT · Lactate threshold:").closest("p");
    expect(line?.textContent).toContain("5:06/km");
    expect(line?.textContent).toContain("11.3 km/h");
    expect(line?.textContent).toContain(
      "the pace you logged from your test, on the Data tab",
    );
    cleanup();

    render(<TrainingPacesCard summary={summary(0, 306)} />);
    expect(
      screen.getByText("LT · Lactate threshold:").closest("p")?.textContent,
    ).toContain("11.8 km/h");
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
