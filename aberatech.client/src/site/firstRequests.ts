/**
 * The address of the first API request each owner page makes.
 *
 * Two places need each one: the feature's own client, which sends the
 * request, and site/meta.ts, which starts the same request from the page's
 * head. meta.ts is part of the entry script every visitor downloads. When it
 * imported these from the feature clients, the entry script carried those
 * clients whole: 27 /api/fitness addresses, 18 /api/alerts, and 6
 * /api/devbox on 2026-12-02, in a script sent to people who can use none of
 * them.
 *
 * So this file imports nothing. firstRequests.test.ts holds it to that, and
 * the page budgets count the API addresses in the built entry script.
 */

/** Who is signed in. Asked first by every page that is the owner's alone. */
export const accountUrl = "/api/scheduling/admin/me";

/** /alerts: the state of the alerts and whether they are configured. */
export const alertsStatusUrl = "/api/alerts/status";

/** /asks: what Claude sessions need the owner to do. */
export const asksUrl = "/api/asks";

/** /devbox: whether the box is running. */
export const devBoxStatusUrl = "/api/devbox/status";

/** /fitness: who is asking, and what the console may show them. */
export const fitnessMeUrl = "/api/fitness/me";

/** /marksmanship: the plan and the training log. */
export const marksmanshipUrl = "/api/marksmanship";

/** /playbook: the tree of pages. */
export const playbookTreeUrl = "/api/playbook";

/** /schedule: the day's slots, asked with the viewer's zone. */
export const scheduleStateUrl = "/api/scheduling/state";

/** The Evoke plan on the /fitness Plan tab: its workouts and notes. */
export const trainingPlanUrl = "/api/training-plan";

/** Where one of the owner's saved documents lives. */
export const documentUrl = (key: string): string => `/api/progress/${key}`;

/** The key the bookmarks are saved under, and so the address /links loads. */
export const linksDocumentKey = "links";

/** The key the plan is saved under, and so the address /plan loads. */
export const planDocumentKey = "plan";
