import { type APIRequestContext, expect, test } from "@playwright/test";

/** What a fitness test can leave on the server, and a later one reads. */
type FitnessState = {
  settings: Record<string, unknown>;
  /** Each row's delete path. */
  rows: string[];
};

// Settings the server works out, or takes from another log.
const DERIVED = new Set([
  "currentWeightKg",
  "maxWeightAdjustmentFraction",
  "anchorDistanceMeters",
  "anchorSeconds",
  "referenceHr",
  "ltHr",
  "ltSecondsPerKm",
]);

// race-paces.owner.spec.ts runs beside fitness.owner.spec.ts and logs its own.
const ELSEWHERE = "max-hr";

export async function readFitnessState(
  request: APIRequestContext,
): Promise<FitnessState> {
  const read = async (path: string) => {
    const answer = await request.get(`/api/fitness/${path}`);
    expect(answer.ok(), `${path} answers ${answer.status()}`).toBe(true);
    return answer.json();
  };
  const [summary, runs, thresholds, rates] = await Promise.all([
    read("summary"),
    read("activities"),
    read("thresholds"),
    read("resting-rates"),
  ]);
  type Row = { id: string; kind?: string; removable?: boolean };
  const under = (path: string, held: Row[]) =>
    held.map((row) => `${path}/${row.id}`);
  return {
    settings: Object.fromEntries(
      Object.entries(summary.settings).filter(([key]) => !DERIVED.has(key)),
    ),
    rows: [
      ...under(
        "races",
        summary.efforts.filter((row: Row) => row.removable),
      ),
      ...under("activities", runs.activities),
      ...under(
        "thresholds",
        thresholds.filter((row: Row) => row.kind !== ELSEWHERE),
      ),
      ...under("resting-rates", rates),
    ].sort(),
  };
}

/** Removes every row added since `before`, and puts its settings back. */
export async function restoreFitnessState(
  request: APIRequestContext,
  before: FitnessState,
) {
  const now = await readFitnessState(request);
  for (const row of now.rows.filter((path) => !before.rows.includes(path))) {
    const gone = await request.delete(`/api/fitness/${row}`);
    expect(gone.ok(), `${row} is removed`).toBe(true);
  }
  const moved = Object.entries(before.settings).filter(
    ([key, value]) =>
      JSON.stringify(now.settings[key]) !== JSON.stringify(value),
  );
  if (moved.length === 0) return;
  const back = await request.patch("/api/fitness/settings", {
    data: Object.fromEntries(moved),
  });
  expect(back.ok(), await back.text()).toBe(true);
}

/**
 * Takes back what a failed test left on the server.
 *
 * A test removes its own rows in its last lines, and one that fails never
 * gets there. On 2027-01-02 a race left by one test moved the VDOT of a test
 * 2,000 lines further on, and a run left by another made the goals page too
 * tall. Weigh-ins stay: the API has no delete for them.
 */
export function restoreAfterFailure() {
  let before: FitnessState;
  // A failure ends the worker, so the next test's worker reads this again.
  test.beforeAll(async ({ request }) => {
    before = await readFitnessState(request);
  });
  test.afterEach(async ({ request }, info) => {
    if (info.status !== info.expectedStatus) {
      await restoreFitnessState(request, before);
    }
  });
}
