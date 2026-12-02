import { expect, test } from "@playwright/test";

// How the site reaches the browser. Each assertion pins a delivery regression
// that is invisible to unit tests and easy to ship: an uncompressed bundle, a
// hashed asset served with max-age=0 (every return visit re-validates it), a
// cached document (deploys stop reaching returning visitors), a cookie on a
// static response (the CDN stops caching it), or a public page that is blank
// until its script runs (a crawler indexes the blank).

type Page = import("@playwright/test").Page;
type Response = import("@playwright/test").Response;

/**
 * The public pages baked to HTML at build time, with the heading each one
 * carries. A copy of aberatech.client/src/site/prerenderedRoutes.ts and the
 * titles in sections.ts, kept honest by the cross-check against
 * /app-routes.json below: a page renamed or removed there fails here rather
 * than quietly leaving nothing under test.
 */
const prerendered: Record<string, string> = {
  "/": "Neb Abera",
  "/guides": "Guides",
  "/projects": "Projects",
  "/transition": "The Military Transition Guide I Wish I Had",
  "/technical": "Learning Software Development",
  "/rf-training": "Tactically Relevant RF Training",
  "/signal-processing": "Learning Signal Processing",
  "/quantum-cryptography": "Learning Quantum and Post-Quantum Cryptography",
  "/links": "Bookmarks",
  "/plan": "Career plan",
  "/devbox": "Dev box",
  "/alerts": "Calendar alerts",
  "/schedule": "Schedule time with me",
  "/schedule/admin": "Run the queue",
  "/fitness": "Military athlete console",
  "/planner": "Graduate course planner",
  "/dates": "Dates and countdowns",
  "/network": "Network",
  "/playbook": "Leadership playbook",
  "/marksmanship": "Marksmanship",
  "/training-plan": "Evoke plan",
};

async function loadHome(page: Page) {
  const responses: Response[] = [];
  page.on("response", (res) => responses.push(res));
  await page.goto("/");
  await expect(page.getByRole("heading", { level: 1 })).toContainText("Abera");
  return responses;
}

const pathOf = (res: Response) => new URL(res.url()).pathname;
const isAsset = (res: Response) => pathOf(res).startsWith("/assets/");

test("the bundle is served compressed", async ({ page }) => {
  const responses = await loadHome(page);

  const compressible = responses.filter(
    (res) => isAsset(res) && /\.(js|css)$/.test(pathOf(res)),
  );
  expect(compressible.length).toBeGreaterThan(0);

  for (const res of compressible) {
    const encoding = (await res.headerValue("content-encoding")) ?? "identity";
    expect(encoding, `${res.url()} left the server uncompressed`).toMatch(
      /gzip|br|zstd/,
    );
  }
});

test("hashed assets are cacheable, the document is not", async ({ page }) => {
  const responses = await loadHome(page);

  // Vite content-hashes everything under /assets, so a change produces a new
  // URL and the old one can be cached forever.
  const assets = responses.filter(isAsset);
  expect(assets.length).toBeGreaterThan(0);
  for (const res of assets) {
    const cache = (await res.headerValue("cache-control")) ?? "";
    expect(cache, `${res.url()} is not cacheable`).toContain("immutable");
  }

  // The document is the one URL that must stay fresh: it is where the hashed
  // names live, so caching it means deploys stop reaching returning visitors.
  const doc = responses.find((res) => pathOf(res) === "/");
  expect(doc).toBeDefined();
  const docCache = (await doc?.headerValue("cache-control")) ?? "";
  expect(docCache).toContain("no-cache");
});

test("the document and hashed assets set no cookies", async ({ page }) => {
  // A Set-Cookie on a static response makes it per-visitor: the CDN will not
  // cache it (or worse, caches one visitor's cookie for everyone), and every
  // asset request starts carrying the cookie back. The only cookie this site
  // issues is the host's admin session, and only on sign-in.
  const responses = await loadHome(page);

  const doc = responses.find((res) => pathOf(res) === "/");
  const assets = responses.filter(isAsset);
  expect(doc).toBeDefined();
  expect(assets.length).toBeGreaterThan(0);

  for (const res of [doc, ...assets]) {
    const cookies = (await res?.headersArray())?.filter(
      (header) => header.name.toLowerCase() === "set-cookie",
    );
    expect(cookies, `${res?.url()} sets a cookie`).toEqual([]);
  }
});

test("every prerendered page is one the app can render", async ({
  request,
}) => {
  // The build writes the router's own list of pages beside the bundle, and
  // the server answers 404 to anything outside it. The list above is a copy
  // of a subset; this is what keeps the copy from going stale.
  const response = await request.get("/app-routes.json");
  expect(response.status()).toBe(200);
  const routes: string[] = await response.json();

  for (const path of Object.keys(prerendered)) {
    expect(routes, `${path} is no longer a page of the app`).toContain(path);
  }
});

for (const [path, heading] of Object.entries(prerendered)) {
  test(`${path} is readable before any JavaScript runs`, async ({
    browser,
  }) => {
    // Prerendering's whole promise: first paint is the page, not a blank
    // shell waiting on the bundle, and a crawler reading the HTML sees the
    // words. A browser with JavaScript disabled is the strictest proof.
    const context = await browser.newContext({ javaScriptEnabled: false });
    const page = await context.newPage();
    const response = await page.goto(path);

    expect(response?.status()).toBe(200);
    await expect(
      page.getByRole("heading", { level: 1, name: heading }),
    ).toBeVisible();

    await context.close();
  });
}

// The owner's pages start their first API request from a script in the
// head, and the page's own fetch takes that answer. An engine that asked
// again (WebKit did, for a fetch preload) shows up here as a second GET.
const firstRequest: Record<string, string> = {
  "/links": "/api/progress/links",
  "/plan": "/api/progress/plan",
  "/devbox": "/api/devbox/status",
  "/alerts": "/api/alerts/status",
  "/schedule": "/api/scheduling/state",
  "/fitness": "/api/fitness/me",
  "/planner": "/api/scheduling/admin/me",
  "/dates": "/api/scheduling/admin/me",
  "/network": "/api/scheduling/admin/me",
  "/playbook": "/api/playbook",
  "/marksmanship": "/api/marksmanship",
  "/training-plan": "/api/training-plan",
};

for (const [path, api] of Object.entries(firstRequest)) {
  test(`${path} asks for ${api} once, from the head`, async ({ page }) => {
    const asked: string[] = [];
    page.on("request", (request) => {
      if (new URL(request.url()).pathname === api) asked.push(request.method());
    });
    const answered = page.waitForResponse(
      (response) => new URL(response.url()).pathname === api,
    );
    await page.goto(path);
    await answered;
    await expect(page.getByLabel("Loading")).toHaveCount(0);

    expect(asked).toEqual(["GET"]);
  });
}

test("a path the app does not know gets the empty shell, not another page", async ({
  request,
}) => {
  // Every page is prerendered, so the fallback's spa.html now serves only
  // the paths nobody shipped. Its root must stay empty. Serving the home
  // page's baked markup there would flash the wrong page and then hydrate
  // against DOM that contradicts it.
  const response = await request.get("/definitely-not-a-page");

  expect(response.status()).toBe(404);
  expect(await response.text()).toMatch(/<div id="root"><\/div>/);
});

test("an API path nobody mapped is an empty 404 that is never stored", async ({
  request,
}) => {
  // The shell with no-cache was the answer until 2026-12-02. A caller that
  // expects JSON gets a status and nothing to parse, and no cache keeps it.
  const response = await request.get("/api/definitely-not-a-route");

  expect(response.status()).toBe(404);
  expect(await response.text()).toBe("");
  expect(response.headers()["cache-control"]).toBe("no-store");
});

test("robots.txt is built from the route list", async ({ request }) => {
  // tools/prerender.mjs writes it from the unlisted routes. The copy under
  // public/ named 6 of the 11, and its "/plan" prefix covered /planner.
  const response = await request.get("/robots.txt");
  expect(response.status()).toBe(200);
  const rules = (await response.text()).split("\n");

  expect(rules).toContain("User-agent: *");
  expect(rules).toContain("Disallow: /api/");
  for (const path of ["/fitness", "/playbook", "/training-plan", "/plan"]) {
    expect(rules).toContain(`Disallow: ${path}$`);
    expect(rules).toContain(`Disallow: ${path}/`);
  }
  expect(rules).not.toContain("Disallow: /plan");
  expect(rules.some((rule) => rule.startsWith("Sitemap: "))).toBe(true);
});

// The critical path of a prerendered page. A stylesheet link holds first
// paint until it arrives, and a script the page asks for only after the
// entry has run starts a second wave of requests. So every page carries its
// few style rules inline and names every script it loads in its own HTML,
// where the browser starts all of them at once.
const firstLoad = Object.keys(prerendered);

const linked = (html: string, pattern: RegExp) =>
  [...html.matchAll(pattern)].map(
    (match) => new URL(match[1], "http://x").pathname,
  );

for (const path of firstLoad) {
  test(`${path} has no render-blocking stylesheet`, async ({ request }) => {
    const html = await (await request.get(path)).text();

    expect(html).not.toMatch(/<link[^>]*rel="stylesheet"/);
  });

  test(`${path} names every script it loads in its HTML`, async ({ page }) => {
    const scripts: string[] = [];
    // By path rather than resourceType: Firefox reports a dynamic import
    // as "other", and a filter on "script" passed it unseen.
    page.on("request", (request) => {
      const { pathname } = new URL(request.url());
      if (pathname.endsWith(".js")) scripts.push(pathname);
    });
    const response = await page.goto(path);
    // Loaded means the page's own chunk has run: React has attached its
    // fiber to the heading. Firefox reports the network idle before the
    // entry has run at all, so idle alone would pass an empty list.
    await page.waitForFunction(() => {
      const heading = document.querySelector("h1");
      return (
        heading !== null &&
        Object.keys(heading).some((key) => key.startsWith("__reactFiber"))
      );
    });
    await page.waitForLoadState("networkidle");
    const html = (await response?.text()) ?? "";
    const named = new Set([
      ...linked(html, /<script[^>]*\ssrc="([^"]+)"/g),
      ...linked(html, /<link[^>]*rel="modulepreload"[^>]*href="([^"]+)"/g),
      ...linked(html, /<link[^>]*href="([^"]+)"[^>]*rel="modulepreload"/g),
    ]);

    expect(scripts.length).toBeGreaterThan(0);
    expect(scripts.filter((script) => !named.has(script))).toEqual([]);
  });
}

test("switching the color scheme holds transitions off", async ({ page }) => {
  // AppTheme sets this class on the root for one tick while the scheme
  // changes. The rule it relies on lives in index.html's head, allowed by
  // the CSP by its hash. A CSP refusal or a lost rule shows here as
  // elements still carrying a transition.
  await page.goto("/");
  await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
  const transitioning = (on: boolean) =>
    page.evaluate((add) => {
      document.documentElement.classList.toggle("scheme-switching", add);
      return [...document.querySelectorAll("body *")].filter((element) =>
        getComputedStyle(element)
          .transitionDuration.split(",")
          .some((duration) => Number.parseFloat(duration) > 0),
      ).length;
    }, on);

  expect(await transitioning(false)).toBeGreaterThan(0);
  expect(await transitioning(true)).toBe(0);
});
