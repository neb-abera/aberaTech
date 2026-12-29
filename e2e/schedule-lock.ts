import { mkdir, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { test } from "@playwright/test";

const held = join(tmpdir(), "e2e-schedule-lock");

/**
 * Gives a spec file /schedule to itself.
 *
 * An open queue replaces the times for everybody, and the owner specs of one
 * engine run side by side. On 2026-12-25 queue.owner.spec.ts opened its queue
 * while booking-links.owner.spec.ts read the times, and there were none.
 * Workers are processes, so the lock is a directory: making one succeeds for
 * exactly one of them.
 */
export function holdSchedule() {
  test.beforeAll(async () => {
    test.setTimeout(180_000);
    for (;;) {
      try {
        await mkdir(held);
        return;
      } catch (error) {
        if ((error as NodeJS.ErrnoException).code !== "EEXIST") throw error;
        await new Promise((resolve) => setTimeout(resolve, 200));
      }
    }
  });
  test.afterAll(() => rm(held, { recursive: true, force: true }));
}
