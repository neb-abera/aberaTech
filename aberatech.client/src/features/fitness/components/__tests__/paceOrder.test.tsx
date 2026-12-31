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

/** What one tab prints for a zone: its paces as m:ss, its speeds as written. */
interface Printed {
  paces: string[];
  speeds: string;
}

const pacesIn = (text: string) => (text.match(/\d+:\d\d/g) ?? []).sort();

/** A summary whose anchor and settings hold one VDOT, as on his account. */
const anchored = (lt: number | null) => ({
  ...pacesSummary(lt),
  anchor: { vdot: 45 },
});

/** Each zone's strings on the Calculators tab's card, and the VDOT it names. */
function calculatorsPrinted(lt: number | null) {
  const { container, unmount } = render(
    <TrainingPacesCard summary={anchored(lt) as never} />,
  );
  const byZone = new Map<string, Printed>();
  for (const line of container.querySelectorAll("p")) {
    const label = line.querySelector("strong");
    if (!label) continue;
    const text = line.textContent ?? "";
    byZone.set(zone(label.textContent), {
      paces: pacesIn(text.split("·")[1] ?? ""),
      speeds: /· ([\d.]+(?: to [\d.]+)?) km\/h/.exec(text)?.[1] ?? "",
    });
  }
  const vdot = /VDOT (\d+(?:\.\d+)?)/.exec(container.textContent ?? "")?.[1];
  unmount();
  return { byZone, vdot };
}

/** Each zone's strings in the Training tab's table, and the VDOT it names. */
function trainingPrinted(lt: number | null) {
  const { container, unmount } = render(
    <DanielsPlan
      plan={{ status: "ready", runs: twoWeeks }}
      summary={anchored(lt) as never}
      onRetry={() => {}}
    />,
  );
  const table = screen.getByRole("table", { name: "Your training paces" });
  const byZone = new Map<string, Printed>();
  for (const row of within(table).getAllByRole("row").slice(1)) {
    const [head, pace, speed] = [...row.querySelectorAll("th, td")];
    byZone.set(zone(head.textContent), {
      paces: pacesIn(pace.textContent ?? ""),
      speeds: speed.textContent ?? "",
    });
  }
  const vdot = /VDOT today, (\d+(?:\.\d+)?)/.exec(
    container.textContent ?? "",
  )?.[1];
  unmount();
  return { byZone, vdot };
}

/**
 * Neb, 2026-12-31: "fix the rounding mismatches too". The Calculators tab
 * printed a whole treadmill speed as "12" and the Training tab as "12.0", and
 * the card named the VDOT to no decimal where the table gave one. In the
 * fixture the fast end of T is a whole speed at 1% incline.
 */
describe("the Training and Calculators tabs print each pace row alike", () => {
  it.each([null, 306, 278])("with an LT pace of %s", (lt) => {
    const calculators = calculatorsPrinted(lt);
    const training = trainingPrinted(lt);
    expect([...calculators.byZone.keys()]).toEqual([...training.byZone.keys()]);
    for (const [name, printed] of training.byZone) {
      expect([name, calculators.byZone.get(name)]).toEqual([name, printed]);
    }
    // The case this guards: a whole speed, printed with its ".0". It is the
    // fast end of T, which a band prints first.
    expect(training.byZone.get("T")?.speeds).toMatch(/^\d+\.0 to /);
    expect(calculators.vdot).toBe("45.0");
    expect(training.vdot).toBe("45.0");
  });
});
