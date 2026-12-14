import { expect, test } from "@playwright/test";

// The Evoke plan's API as a visitor, in every engine: the plan is the
// owner's, so its files are refused without a session. /fitness asks a
// visitor to sign in before the plan is ever requested.

test("a plan file asked for directly is refused without a session", async ({
  request,
}) => {
  const plan = "0000e70e-0000-0000-0000-000000000000";
  for (const path of [
    `/api/training-plan/files/${plan}`,
    `/api/training-plan/files/${plan}:0`,
  ]) {
    expect((await request.get(path)).status(), path).toBe(401);
  }
});
