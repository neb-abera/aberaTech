import { expect, type Page, test } from "@playwright/test";

// The owner's pages, end to end, against the compose app: sign in by the
// real button (a Development route issues the cookie, see compose.yaml),
// then every control on /devbox and /links as the owner presses it. The
// dev box behind /devbox is the in-memory one; the agent is this suite,
// reporting with the token compose sets. Serial: the pages hold state on
// the server that each test builds on and the last one clears.

test.describe.configure({ mode: "serial" });

const heartbeatToken = "development-heartbeat-token";

async function signIn(page: Page, path: string) {
  await page.goto(path);
  // The page shows a spinner until the account probe answers, then either
  // the sign-in button or the owner's controls. Wait for one of those, not
  // for the spinner, which may not have rendered yet.
  const settled =
    'a:has-text("Sign in with Google"), button:has-text("Refresh"), button:has-text("Upload")';
  await page.locator(settled).first().waitFor({ timeout: 15_000 });
  const button = page.getByRole("link", { name: "Sign in with Google" });
  if (await button.count()) {
    await button.click();
    await page.waitForURL(`**${path}`);
    await page.locator(settled).first().waitFor({ timeout: 15_000 });
    // Say plainly when the sign-in did not take, rather than failing later
    // on a control that is only there for the owner. (/links under the
    // compose app is the owner's without a cookie: Fitness__DevelopmentOwner
    // opens the document routes, so its page shows no button.)
    const me = await (
      await page.request.get("/api/scheduling/admin/me")
    ).json();
    expect(
      me.signedIn,
      `signed in after the button: ${JSON.stringify(me)}`,
    ).toBe(true);
  }
}

test.describe("/devbox", () => {
  test("Start brings the box up, the agent's report shows the link, Hold and Park reach the agent", async ({
    page,
    request,
  }) => {
    await signIn(page, "/devbox");
    await expect(page.locator('[aria-label^="Power state:"]')).toBeVisible();

    // Whatever an earlier run left: park first. page.request carries the
    // owner cookie, and the fake box parks on the order at once.
    await page.request.post("/api/devbox/park");
    // That order sits in the queue until an agent takes it. Take it now, so
    // the reports below see only what this test queues.
    await request.post("/api/devbox/heartbeat", {
      headers: { Authorization: `Bearer ${heartbeatToken}` },
      data: {
        remoteControl: "inactive",
        sessions: 0,
        load: 0,
        uptimeSeconds: 1,
      },
    });
    await page.getByRole("button", { name: "Refresh" }).click();
    const start = page.getByRole("button", { name: "Start dev box" });
    await expect(start).toBeEnabled();
    await start.click();

    await expect(page.getByText(/Azure is starting the box/)).toBeVisible();
    await expect(
      page.locator('[aria-label="Power state: running"]'),
    ).toBeVisible({ timeout: 20_000 });
    await expect(start).toBeDisabled();

    // The last report said the service was down; the page says so.
    await expect(
      page.getByText(/Remote Control has not connected/),
    ).toBeVisible();

    // The agent reports, as the box does once a minute.
    const report = await request.post("/api/devbox/heartbeat", {
      headers: { Authorization: `Bearer ${heartbeatToken}` },
      data: {
        remoteControl: "active",
        sessions: 2,
        load: 0.7,
        uptimeSeconds: 120,
        holdUntil: null,
        environmentUrl: "https://claude.ai/code?environment=env_e2e",
        claudeLogin: "ok",
      },
    });
    expect(report.status()).toBe(200);
    // The reply also carries the box read orders (loseIt, withings), each
    // true at most once a day, so an earlier heartbeat may have taken them.
    const reply = await report.json();
    expect(reply).toMatchObject({
      holdMinutes: null,
      park: false,
      login: false,
      loginCode: null,
    });
    expect(typeof reply.loseIt).toBe("boolean");
    expect(typeof reply.withings).toBe("boolean");

    await page.getByRole("button", { name: "Refresh" }).click();
    await expect(
      page.getByText(/Remote Control is up with 2 sessions/),
    ).toBeVisible();
    const open = page.getByRole("link", { name: "Open devbox in Claude" });
    await expect(open).toHaveAttribute(
      "href",
      "https://claude.ai/code?environment=env_e2e",
    );

    // Hold, then Park: both queued for the agent, and handed over once.
    await page.getByRole("button", { name: "Hold 2 h" }).click();
    await expect(page.getByText(/Hold for 2 hours queued/)).toBeVisible();
    page.once("dialog", (dialog) => dialog.accept());
    await page.getByRole("button", { name: "Park now" }).click();
    await expect(page.getByText(/Park queued/)).toBeVisible();

    const orders = await request.post("/api/devbox/heartbeat", {
      headers: { Authorization: `Bearer ${heartbeatToken}` },
      data: {
        remoteControl: "active",
        sessions: 0,
        load: 0.1,
        uptimeSeconds: 200,
      },
    });
    expect(await orders.json()).toMatchObject({
      holdMinutes: 120,
      park: true,
      login: false,
      loginCode: null,
    });
    const again = await request.post("/api/devbox/heartbeat", {
      headers: { Authorization: `Bearer ${heartbeatToken}` },
      data: {
        remoteControl: "active",
        sessions: 0,
        load: 0.1,
        uptimeSeconds: 260,
      },
    });
    expect(await again.json()).toMatchObject({
      holdMinutes: null,
      park: false,
      login: false,
      loginCode: null,
    });

    // The fake box parked itself on the order, as the real one does.
    await page.getByRole("button", { name: "Refresh" }).click();
    await expect(
      page.locator('[aria-label="Power state: deallocated"]'),
    ).toBeVisible();
  });

  test("a wrong agent token is refused and a visitor is sent to sign in", async ({
    request,
    browser,
  }) => {
    const wrong = await request.post("/api/devbox/heartbeat", {
      headers: { Authorization: "Bearer not-the-token" },
      data: { sessions: 1 },
    });
    expect(wrong.status()).toBe(401);

    const visitor = await browser.newContext();
    const page = await visitor.newPage();
    await page.goto("/devbox");
    await expect(
      page.getByRole("link", { name: "Sign in with Google" }),
    ).toBeVisible();
    await visitor.close();
  });

  test("An expired Claude login is said plainly, and Sign in again carries the link and the code to the box", async ({
    page,
    request,
  }) => {
    const heartbeat = (data: Record<string, unknown>) =>
      request.post("/api/devbox/heartbeat", {
        headers: { Authorization: `Bearer ${heartbeatToken}` },
        data: { sessions: 0, load: 0, uptimeSeconds: 60, ...data },
      });
    await signIn(page, "/devbox");
    await page.request.post("/api/devbox/start");
    await heartbeat({ remoteControl: "activating", claudeLogin: "expired" });
    const refresh = page.getByRole("button", { name: "Refresh" });
    const expired = page.getByText(
      /Claude login expired\. Remote Control cannot start/,
    );
    await expect(async () => {
      await refresh.click();
      await expect(expired).toBeVisible({ timeout: 1000 });
    }).toPass();
    await expect(page.getByText(/Remote Control is up with/)).toHaveCount(0);

    await page.getByRole("button", { name: "Sign in again" }).click();
    await expect(page.getByText(/link appears here/)).toBeVisible();
    const started = await heartbeat({
      remoteControl: "activating",
      claudeLogin: "expired",
      loginUrl: "https://claude.com/cai/oauth/authorize?state=e2e",
    });
    expect((await started.json()).login).toBe(true);

    await refresh.click();
    await expect(
      page.getByRole("link", { name: "Open the Claude sign-in" }),
    ).toHaveAttribute(
      "href",
      "https://claude.com/cai/oauth/authorize?state=e2e",
    );
    await page.getByLabel("Code from Claude").fill("e2e_code-123#state");
    await page.getByRole("button", { name: "Send code" }).click();
    await expect(page.getByText(/Code sent/)).toBeVisible();
    const coded = await heartbeat({
      remoteControl: "active",
      claudeLogin: "ok",
    });
    expect((await coded.json()).loginCode).toBe("e2e_code-123#state");

    await refresh.click();
    await expect(expired).toHaveCount(0);
    await page.request.post("/api/devbox/park");
    await heartbeat({ remoteControl: "inactive", claudeLogin: "ok" });
  });
});

test.describe("/links", () => {
  const first = `<!DOCTYPE NETSCAPE-Bookmark-file-1>
<DL><p>
    <DT><H3>Bookmarks bar</H3>
    <DL><p>
        <DT><H3>E2E MITRE</H3>
        <DL><p>
            <DT><A HREF="https://e2e.example/mitre" TAGS="e2e-mitre">MITRE home (e2e)</A>
            <DT><H3>Crypto</H3>
            <DL><p>
                <DT><A HREF="https://e2e.example/pqc" TAGS="e2e-mitre">PQC (e2e)</A>
                <DD>Two deep.
            </DL><p>
        </DL><p>
        <DT><A HREF="https://e2e.example/army" TAGS="e2e-army">HRC (e2e)</A>
    </DL><p>
</DL><p>
`;
  const second = `<!DOCTYPE NETSCAPE-Bookmark-file-1>
<DL><p>
    <DT><A HREF="https://e2e.example/mitre">MITRE, renamed (e2e)</A>
    <DT><A HREF="https://e2e.example/army">HRC (e2e)</A>
    <DD>A note from the second file.
</DL><p>
`;

  const upload = async (page: Page, name: string, body: string) => {
    await page
      .locator('input[aria-label="Bookmark file to upload"]')
      .setInputFiles({
        name,
        mimeType: "text/html",
        buffer: Buffer.from(body),
      });
    return page.locator('[role="alert"]').first();
  };

  test.afterAll(async ({ request }) => {
    // Leave the list as it was: drop everything this suite added.
    const doc = await (await request.get("/api/progress/links"))
      .json()
      .catch(() => null);
    if (!doc?.links) return;
    const kept = doc.links.filter(
      (l: { url: string }) => !l.url.startsWith("https://e2e.example/"),
    );
    const ids = new Set(kept.map((l: { id: string }) => l.id));
    await request.put("/api/progress/links", {
      data: {
        version: 1,
        links: kept,
        conflicts: (doc.conflicts ?? []).filter((c: { linkId: string }) =>
          ids.has(c.linkId),
        ),
      },
    });
  });

  test("the list is asked for once, by the head, and the frame is there before it", async ({
    page,
  }) => {
    // A script in the head asks for /api/progress/links and the page's own
    // fetch takes that answer. WebKit ignored a fetch preload and asked
    // again, which showed up here as a second request.
    const asked: string[] = [];
    page.on("request", (request) => {
      if (new URL(request.url()).pathname === "/api/progress/links")
        asked.push(request.method());
    });
    await signIn(page, "/links");
    await page.getByRole("button", { name: "Upload" }).waitFor();
    expect(asked).toEqual(["GET"]);

    // Prerendered: the title and intro are in the document itself.
    const html = await (await page.request.get("/links")).text();
    expect(html).toContain("One list, kept on the server");
    expect(html).toContain("__earlyRequest");
  });

  test("an export keeps its folders and tags, a second one asks before changing anything", async ({
    page,
  }) => {
    await signIn(page, "/links");
    await expect(page.getByRole("button", { name: "Upload" })).toBeVisible();

    const report = await upload(page, "first.html", first);
    await expect(report).toContainText("first.html: 3 added");
    await expect(
      page.getByRole("list", { name: "Links under E2E MITRE / Crypto" }),
    ).toBeVisible();
    await expect(page.getByRole("link", { name: "PQC (e2e)" })).toBeVisible();

    const again = await upload(page, "second.html", second);
    await expect(again).toContainText("1 to resolve");
    // The title stayed; the note that was empty was filled without a question.
    await expect(
      page.getByRole("link", { name: "MITRE home (e2e)" }),
    ).toBeVisible();
    await expect(page.getByText(/A note from the second file/)).toBeVisible();

    const card = page.getByRole("region", {
      name: "Conflict on MITRE home (e2e)",
    });
    await expect(card).toContainText("MITRE, renamed (e2e)");
    await card.getByRole("button", { name: "Take the file's" }).click();
    await expect(
      page.getByRole("link", { name: "MITRE, renamed (e2e)" }),
    ).toBeVisible();
    await expect(page.getByRole("region", { name: /Conflict on/ })).toHaveCount(
      0,
    );
    // The save is a beat behind each change; leave once it has landed.
    await expect(page.getByText("Saved", { exact: true })).toBeVisible({
      timeout: 10_000,
    });
  });

  test("a file keeps its order on the page, moves stick, and the download keeps them", async ({
    page,
  }) => {
    const ordered = `<!DOCTYPE NETSCAPE-Bookmark-file-1>
<DL><p>
    <DT><H3>E2E Order</H3>
    <DL><p>
        <DT><A HREF="https://e2e.example/order-1">Zulu (e2e)</A>
        <DT><A HREF="https://e2e.example/order-2">Alpha (e2e)</A>
        <DT><A HREF="https://e2e.example/order-3">Mike (e2e)</A>
    </DL><p>
</DL><p>
`;
    const titles = () =>
      page
        .getByRole("list", { name: "Links under E2E Order" })
        .getByRole("link")
        .allTextContents();

    await signIn(page, "/links");
    await expect(page.getByRole("button", { name: "Upload" })).toBeVisible();
    const report = await upload(page, "ordered.html", ordered);
    await expect(report).toContainText("ordered.html: 3 added");
    expect(await titles()).toEqual(["Zulu (e2e)", "Alpha (e2e)", "Mike (e2e)"]);

    await page.getByRole("button", { name: "Move Mike (e2e) up" }).click();
    await page.getByRole("button", { name: "Move Mike (e2e) up" }).click();
    await expect
      .poll(titles)
      .toEqual(["Mike (e2e)", "Zulu (e2e)", "Alpha (e2e)"]);
    await expect(page.getByText("Saved", { exact: true })).toBeVisible({
      timeout: 10_000,
    });

    // The order is the saved one, not just what this tab remembers.
    await page.reload();
    await expect
      .poll(titles, { timeout: 15_000 })
      .toEqual(["Mike (e2e)", "Zulu (e2e)", "Alpha (e2e)"]);

    const download = page.waitForEvent("download");
    await page.getByRole("button", { name: "Download", exact: true }).click();
    const text = (
      await (await (await download).createReadStream()).toArray()
    ).join("");
    const inFile = [...text.matchAll(/order-\d"[^>]*>([^<]*)</g)].map(
      (m) => m[1],
    );
    expect(inFile).toEqual(["Mike (e2e)", "Zulu (e2e)", "Alpha (e2e)"]);
  });

  test("a tag narrows the page and the download carries just that tag", async ({
    page,
  }) => {
    await signIn(page, "/links");
    const tags = page.getByRole("group", { name: "Tags" });
    await expect(tags).toBeVisible({ timeout: 15_000 });
    await tags.getByText("e2e-army").click();
    await expect(page.getByRole("link", { name: "HRC (e2e)" })).toBeVisible();
    await expect(page.getByRole("link", { name: "PQC (e2e)" })).toHaveCount(0);

    const download = page.waitForEvent("download");
    await page.getByRole("button", { name: "Download" }).click();
    const file = await download;
    expect(file.suggestedFilename()).toMatch(
      /^links-e2e-army-\d{4}-\d{2}-\d{2}\.html$/,
    );
    const text = (await (await file.createReadStream()).toArray()).join("");
    expect(text).toContain("https://e2e.example/army");
    expect(text).not.toContain("https://e2e.example/pqc");
    expect(text).toContain('TAGS="e2e-army"');
  });

  test("a tag sits as a chip beside the host, not stretched across the row", async ({
    page,
  }) => {
    await signIn(page, "/links");
    const row = page
      .getByRole("listitem")
      .filter({ has: page.getByRole("link", { name: "HRC (e2e)" }) })
      .first();
    await expect(row).toBeVisible({ timeout: 15_000 });
    // The chip itself, not its label: a clickable MUI chip is a button, and
    // the label inside it keeps its content width even when the chip does
    // not. Measuring the label passed against the defect.
    const chip = row.getByRole("button", { name: "e2e-army" });
    await expect(chip).toBeVisible();

    const chipBox = await chip.boundingBox();
    const rowBox = await row.boundingBox();
    if (chipBox === null || rowBox === null) throw new Error("no box");
    // The defect this catches: the chip was a child of a block, so it grew
    // to the whole row. A chip for a nine-character tag is under 120px on
    // every engine, and well under a third of the row.
    expect(chipBox.width).toBeLessThan(120);
    expect(chipBox.width).toBeLessThan(rowBox.width / 3);
  });

  // On 2027-01-01 a title with no space in it made the page 447 px wide on a
  // 390 px phone, and each row's six buttons lay over the end of its address.
  test("a phone shows each bookmark whole, with its buttons clear of its words", async ({
    page,
  }) => {
    await page.setViewportSize({ width: 390, height: 844 });
    await signIn(page, "/links");
    const report = await upload(
      page,
      "phone.html",
      `<!DOCTYPE NETSCAPE-Bookmark-file-1>
<DL><p>
    <DT><A HREF="https://e2e.example/long">signin.invented.aHostNameThatHasNoPlaceToBreakInItAnywhere.example</A>
    <DT><A HREF="https://e2e.example/remote" TAGS="e2e-personal">Remote access, an invented page (e2e)</A>
    <DD>A note that runs on past the end of the line.
</DL><p>
`,
    );
    await expect(report).toContainText("phone.html: 2 added");

    const width = await page.evaluate(() => ({
      page: document.documentElement.scrollWidth,
      screen: document.documentElement.clientWidth,
    }));
    expect.soft(width.page, "px the page is wide").toBe(width.screen);

    for (const title of [/^signin\.invented/, /^Remote access, an/]) {
      const row = page
        .getByRole("listitem")
        .filter({ has: page.getByRole("link", { name: title }) });
      const found = await row.evaluate((item) => {
        const buttons = [
          ...item.querySelectorAll("button.MuiIconButton-root"),
        ].map((button) => button.getBoundingClientRect());
        const words: DOMRect[] = [];
        const walk = document.createTreeWalker(item, NodeFilter.SHOW_TEXT);
        while (walk.nextNode()) {
          const range = document.createRange();
          range.selectNodeContents(walk.currentNode);
          words.push(...range.getClientRects());
        }
        const meet = (a: DOMRect, b: DOMRect) =>
          Math.min(a.right, b.right) - Math.max(a.left, b.left) > 0.5 &&
          Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top) > 0.5;
        return {
          buttons: buttons.length,
          least: Math.min(...buttons.flatMap((b) => [b.width, b.height])),
          covered: words.filter((w) => buttons.some((b) => meet(w, b))).length,
          right: Math.max(...buttons.map((b) => b.right)),
        };
      });
      expect(found.buttons).toBe(6);
      expect.soft(found.covered, `${title}: lines under a button`).toBe(0);
      expect.soft(found.least, "px, the smallest button").toBeGreaterThan(33);
      expect.soft(found.right).toBeLessThanOrEqual(width.screen);
    }
  });

  test("Email opens a mail with the file in the body where there is no share sheet", async ({
    page,
  }) => {
    await signIn(page, "/links");
    // Chromium on Linux has no share sheet, so the page takes the mailto
    // path. Record the address the anchor is told to open.
    await page.evaluate(() => {
      (window as unknown as { __hrefs: string[] }).__hrefs = [];
      const click = HTMLAnchorElement.prototype.click;
      HTMLAnchorElement.prototype.click = function (this: HTMLAnchorElement) {
        if (this.href.startsWith("mailto:")) {
          (window as unknown as { __hrefs: string[] }).__hrefs.push(this.href);
          return;
        }
        return click.call(this);
      };
    });
    await page.getByRole("button", { name: "Email" }).click();
    const hrefs = await page.evaluate(
      () => (window as unknown as { __hrefs: string[] }).__hrefs,
    );
    expect(hrefs).toHaveLength(1);
    expect(hrefs[0]).toMatch(/^mailto:\?subject=Links%20/);
    const body = decodeURIComponent(hrefs[0].split("&body=")[1]);
    expect(body).toContain("save it");
    expect(body).toContain("<!DOCTYPE NETSCAPE-Bookmark-file-1>");
  });
});
