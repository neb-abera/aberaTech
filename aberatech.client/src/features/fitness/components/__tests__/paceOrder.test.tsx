// @vitest-environment jsdom
import { cleanup, render, screen, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { pacesSummary } from "../../core/__tests__/paces.fixture";
import { twoWeeks } from "../../core/__tests__/plan.fixture";
import { paceRows } from "../../core/paceRows";
import DanielsPlan from "../DanielsPlan";
import TrainingPacesCard from "../TrainingPacesCard";

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date("2026-06-09T09:00:00"));
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

/** "E" from "E · Easy:" on the Calculators tab and from "E Easy" on Training. */
const zone = (label: string | null) => (label ?? "").split(/[ ·]/)[0];

/** The zones the Calculators tab's card lists, top to bottom. */
function calculatorsOrder(lt: number | null): string[] {
  const { container, unmount } = render(
    <TrainingPacesCard summary={pacesSummary(lt)} />,
  );
  const order = [...container.querySelectorAll("p strong")].map((s) =>
    zone(s.textContent),
  );
  unmount();
  return order;
}

/** The zones the Training tab's table lists, top to bottom. */
function trainingOrder(lt: number | null): string[] {
  const { unmount } = render(
    <DanielsPlan
      plan={{ status: "ready", runs: twoWeeks }}
      summary={pacesSummary(lt)}
      onRetry={() => {}}
    />,
  );
  const table = screen.getByRole("table", { name: "Your training paces" });
  const order = within(table)
    .getAllByRole("rowheader")
    .map((cell) => zone(cell.textContent));
  unmount();
  return order;
}

/**
 * Neb, 2026-12-31: "LT pace isn't in a spot that makes sense". The two tabs
 * each kept their own order, and the Calculators tab's put LT last. Both now
 * list the rows paceRows gives, so a second order fails here.
 */
describe("the Training and Calculators tabs list his paces in one order", () => {
  // No LT logged, slower than T, inside T, faster than T, faster than I.
  it.each([null, 306, 293, 278, 248])("with an LT pace of %s", (lt) => {
    const order = paceRows(pacesSummary(lt)).map((row) => row.zone);
    expect(order).toEqual(
      lt === null
        ? ["E", "Mod", "M", "T", "I", "R"]
        : ["E", "Mod", "M", "T", "LT", "I", "R"],
    );
    expect(calculatorsOrder(lt)).toEqual(order);
    expect(trainingOrder(lt)).toEqual(order);
  });
});
