import http from "node:http";
import {
  brotliCompressSync,
  brotliDecompressSync,
  constants,
  gunzipSync,
  gzipSync,
} from "node:zlib";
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
  "/fitness": "Athlete console",
  "/planner": "Graduate course planner",
  "/dates": "Dates and countdowns",
  "/network": "Network",
  "/playbook": "Leadership playbook",
  "/marksmanship": "Marksmanship",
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

interface RawResponse {
  status: number;
  headers: http.IncomingHttpHeaders;
  body: Buffer;
}

/**
 * One GET with the body as it crossed the wire. Playwright's own client
 * decodes a compressed body, so it cannot say how many bytes were sent.
 */
function rawGet(url: string, acceptEncoding: string): Promise<RawResponse> {
  return new Promise((resolve, reject) => {
    http
      .get(url, { headers: { "accept-encoding": acceptEncoding } }, (res) => {
        const chunks: Buffer[] = [];
        res.on("data", (chunk: Buffer) => chunks.push(chunk));
        res.on("end", () =>
          resolve({
            status: res.statusCode ?? 0,
            headers: res.headers,
            body: Buffer.concat(chunks),
          }),
        );
      })
      .on("error", reject);
  });
}

test("the entry script is sent from a precompressed file, smallest as Brotli", async ({
  baseURL,
  request,
}) => {
  // On 2026-12-02 the live site sent the entry script as 114,980 bytes of
  // Brotli and 91,366 bytes of gzip. The origin compressed each response at
  // its fastest level, and Cloudflare passes an origin's Brotli through as
  // it is. The build now writes a .br (quality 11) and a .gz (level 9)
  // beside every script, and the server sends the file.
  const html = await (await request.get("/")).text();
  const entry = html.match(
    /<script type="module"[^>]*src="(\/assets\/[^"]+\.js)"/,
  )?.[1];
  expect(entry).toBeDefined();
  const url = new URL(entry ?? "", baseURL).href;

  const plain = await rawGet(url, "identity");
  const brotli = await rawGet(url, "br");
  const gzip = await rawGet(url, "gzip");
  const browser = await rawGet(url, "gzip, deflate, br, zstd");

  expect(plain.headers["content-encoding"]).toBeUndefined();
  expect(brotli.headers["content-encoding"]).toBe("br");
  expect(gzip.headers["content-encoding"]).toBe("gzip");
  expect(browser.headers["content-encoding"]).toBe("br");

  // The same script whichever way it was sent.
  expect(brotliDecompressSync(brotli.body).equals(plain.body)).toBe(true);
  expect(gunzipSync(gzip.body).equals(plain.body)).toBe(true);
  expect(browser.body.equals(brotli.body)).toBe(true);

  // Brotli is the smallest, and smaller than the best gzip can do.
  const bestGzip = gzipSync(plain.body, { level: 9 }).length;
  expect(gzip.body.length).toBeLessThanOrEqual(bestGzip);
  expect(brotli.body.length).toBeLessThan(gzip.body.length);
  expect(brotli.body.length).toBeLessThan(bestGzip);

  for (const response of [plain, brotli, gzip, browser]) {
    expect(response.status).toBe(200);
    // A file's length is known before its first byte. A response
    // compressed as it is sent has no Content-Length.
    expect(response.headers["content-length"]).toBe(
      String(response.body.length),
    );
    expect(response.headers["content-type"]).toMatch(/javascript/);
    expect(response.headers["cache-control"]).toBe(
      "public, max-age=31536000, immutable",
    );
    expect(response.headers.vary).toMatch(/accept-encoding/i);
    expect(response.headers["set-cookie"]).toBeUndefined();
  }
});

test("a page is sent as Brotli at the quality the page budgets measure", async ({
  baseURL,
}) => {
  // A page is compressed as it is sent, at quality 5 (PageCompression.cs),
  // and scripts/check-page-budgets.mjs weighs each page at the same
  // quality. A browser offers Zstandard too, and Brotli is the one sent.
  // The framework's fastest level sent the home page as 20,986 bytes on
  // 2026-12-02, where quality 5 is 12,523.
  const url = new URL("/", baseURL).href;
  const plain = await rawGet(url, "identity");
  const sent = await rawGet(url, "gzip, deflate, br, zstd");

  expect(sent.headers["content-encoding"]).toBe("br");
  expect(sent.headers["cache-control"]).toBe("no-cache");
  expect(sent.headers.vary).toMatch(/accept-encoding/i);
  expect(brotliDecompressSync(sent.body).equals(plain.body)).toBe(true);

  const at = (quality: number) =>
    brotliCompressSync(plain.body, {
      params: { [constants.BROTLI_PARAM_QUALITY]: quality },
    }).length;
  // Within 1% of quality 5: the server compresses in pieces as it reads the
  // file, which moves the size by a few bytes. Quality 4 is 9% larger.
  expect(Math.abs(sent.body.length - at(5))).toBeLessThanOrEqual(at(5) / 100);
  expect(sent.body.length).toBeLessThan(at(4));
});

test("the home page preloads its avatar once, from the head", async ({
  page,
  request,
}) => {
  // The head names the avatar ahead of every script and style. React wrote
  // a second preload of the same files at the top of the body, 75,848 bytes
  // later, until the prerender dropped it.
  const html = await (await request.get("/")).text();
  const preloads = [...html.matchAll(/<link\b[^>]*>/gi)]
    .map((match) => ({ tag: match[0], at: match.index }))
    .filter(({ tag }) => /rel="preload"/i.test(tag) && /as="image"/i.test(tag));

  expect(preloads.map(({ tag }) => tag)).toHaveLength(1);
  expect(preloads[0].at).toBeLessThan(html.indexOf("</head>"));

  // It names the files the image itself names, so a browser with scripts
  // off fetches the avatar once and draws it.
  const srcset = preloads[0].tag.match(/imagesrcset="([^"]+)"/i)?.[1];
  expect(srcset).toBeDefined();
  expect(html).toContain(`srcSet="${srcset}"`);

  // Hydration adds none and finds nothing missing. React reports a
  // mismatch between the page and its render as a console error.
  const errors: string[] = [];
  page.on("console", (message) => {
    if (message.type() === "error" && /hydrat|react/i.test(message.text())) {
      errors.push(message.text());
    }
  });
  page.on("pageerror", (error) => errors.push(error.message));
  await page.goto("/");
  await page.waitForFunction(() => {
    const heading = document.querySelector("h1");
    return (
      heading !== null &&
      Object.keys(heading).some((key) => key.startsWith("__reactFiber"))
    );
  });
  await expect(page.locator('link[rel="preload"][as="image"]')).toHaveCount(1);
  expect(errors).toEqual([]);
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

// A page is baked once and hydrated on each visitor's clock. Until
// 2027-01-01 the footer rendered the year on both sides. The end-to-end run
// for a build baked in 2026 crossed midnight UTC, every page failed
// hydration with React error 418, and React rendered the page again in the
// browser. On WebKit that render closed the phone menu under the test's
// click. So each page is opened on a clock one year past its build.
for (const path of Object.keys(prerendered)) {
  test(`${path} hydrates on a clock in the year after its build`, async ({
    page,
    request,
  }) => {
    const html = await (await request.get(path)).text();
    const baked = Number(html.match(/©(?:\s|<[^>]*>)*(\d{4})/)?.[1]);
    expect(baked, `${path} has no year in its footer`).toBeGreaterThan(2000);

    // Midyear at noon UTC is the next year in every time zone. A fixed time
    // leaves the timers running, so the page loads as it does for a visitor.
    await page.clock.setFixedTime(new Date(Date.UTC(baked + 1, 6, 1, 12)));
    const errors: string[] = [];
    page.on("console", (message) => {
      if (message.type() === "error" && /hydrat|react/i.test(message.text())) {
        errors.push(message.text());
      }
    });
    page.on("pageerror", (error) => errors.push(error.message));
    await page.goto(path);
    expect(await page.evaluate(() => new Date().getFullYear())).toBe(baked + 1);
    // Hydrated and committed: the bar's sign-in control appears only after
    // the account probe has answered, and React reports a mismatch before
    // that effect runs. The longest guides took over 5 s to reach it with
    // three engines running.
    await expect(
      page
        .getByRole("banner")
        .getByRole("link", { name: "Sign in", exact: true }),
    ).toBeVisible({ timeout: 20_000 });
    expect(errors).toEqual([]);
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
  for (const path of ["/fitness", "/playbook", "/plan"]) {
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
