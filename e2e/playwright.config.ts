import os from "node:os";
import { defineConfig, devices, type Project } from "@playwright/test";

// owner.spec.ts, owner-alerts.spec.ts and every *.owner.spec.ts.
const owner = /owner.*\.spec\.ts$/;

// The phones run the specs whose layout changes under 900px: the bar and
// its menu, the booking calendar and dialog, the planner rail, and axe
// over every page. The
// delivery, CSP and canvas specs test the server and the root color, which
// a phone viewport does not change, and would add 2 m 30 s of test time.
const phone = /(a11y|planner|schedule|smoke)\.spec\.ts$/;

const engines = {
  chromium: [
    { name: "chromium", use: { ...devices["Desktop Chrome"] } },
    {
      name: "phone-chromium",
      use: { ...devices["Pixel 7"] },
      testMatch: phone,
    },
  ],
  firefox: [{ name: "firefox", use: { ...devices["Desktop Firefox"] } }],
  webkit: [
    { name: "webkit", use: { ...devices["Desktop Safari"] } },
    {
      name: "phone-webkit",
      use: { ...devices["iPhone 15"] },
      testMatch: phone,
    },
  ],
};
type Engine = keyof typeof engines;

// E2E_ENGINE runs one engine's projects, on a database of their own. CI runs
// the three side by side: one after another they took 31 to 43 minutes on
// 2027-01-01, against a limit of 45. Empty or unset runs all three in a row.
const only = process.env.E2E_ENGINE;
if (only && !(only in engines)) {
  throw new Error(
    `E2E_ENGINE is "${only}". Use ${Object.keys(engines).join(", ")}.`,
  );
}
const running = (Object.keys(engines) as Engine[]).filter(
  (engine) => !only || engine === only,
);

const visitorProjects = running
  .flatMap((engine): Project[] => engines[engine])
  .map((project) => ({ ...project, testIgnore: owner }));

const ownerProjects = running.map(
  (engine, index): Project => ({
    name: `owner-${engine}`,
    use: engines[engine][0].use,
    testMatch: owner,
    dependencies:
      index === 0
        ? visitorProjects.map((project) => project.name as string)
        : [`owner-${running[index - 1]}`],
  }),
);

export default defineConfig({
  testDir: ".",
  fullyParallel: true,
  // Half the cores, at most eight: three engines at 24 workers on the dev
  // box put Firefox at 15 s a test and timed the smoke suite out.
  workers: Math.min(8, Math.max(1, Math.floor(os.cpus().length / 2))),
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  // In GitHub Actions, Playwright's built-in github reporter turns failures
  // into inline PR annotations; the list reporter keeps the log readable.
  // `make e2e` runs this suite in a container laid out so the reporter's
  // GITHUB_WORKSPACE-relative paths match the repo (e2e/<file>).
  reporter: process.env.GITHUB_ACTIONS ? [["list"], ["github"]] : "list",
  // Every browser engine, every run. Chromium alone passed a canvas fix on
  // 2026-09-22 that Firefox showed to be no fix at all. The Playwright image
  // `make e2e` runs in ships all three. Two phones besides, one Chromium and
  // one WebKit, because the bar, the booking dialog and the planner rail
  // each have a layout of their own under 900px.
  //
  // The owner specs (any file named for the owner) hold state on the
  // server: the in-memory dev box, the queue, the owner's documents. Two
  // engines on one of them at once would race, so they run as their own
  // projects, one engine after another, after everything else. Within an
  // engine the files run side by side: each owns different state.
  projects: [...visitorProjects, ...ownerProjects],
  use: {
    // The production image behind `make up`, reached over the compose
    // network as app-under-test (compose.yaml says why not `app`).
    baseURL: process.env.E2E_BASE_URL ?? "http://localhost:8080",
    trace: "on-first-retry",
  },
});
