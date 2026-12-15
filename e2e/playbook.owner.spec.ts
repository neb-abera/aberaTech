import { readFile } from "node:fs/promises";
import { expect, test } from "@playwright/test";
import { openAsOwner, openFromBar } from "./owner-session";

// /playbook as the owner, against the compose app and its Notion in memory
// (FakeNotion.cs, made up in the shape of production's playbook): reach it
// from the app bar, read the root page of lists and Office files, open its
// long subpage from the tree, and download a file with its own name.

const ready = 'nav[aria-label="Playbook pages"]';
const subpage =
  "Running a small team: meetings, counseling, and a weekly rhythm too";

test("the owner reaches /playbook from the app bar", async ({ page }) => {
  await openAsOwner(page, "/playbook", ready);
  await page.goto("/guides");
  await openFromBar(page, "Leadership playbook");
  await expect(page).toHaveURL(/\/playbook$/);
  await expect(page.locator(ready)).toBeVisible();
});

test("the owner reads the root page, opens the subpage from the tree, and downloads a file", async ({
  page,
}) => {
  await openAsOwner(page, "/playbook", ready);
  const nav = page.getByRole("navigation", { name: "Playbook pages" });
  const article = page.getByRole("article", { name: "Page" });

  await expect(
    article.getByRole("heading", {
      level: 2,
      name: "Field notes for team leaders",
    }),
  ).toBeVisible();
  await expect(
    article.getByRole("heading", { name: "How we work" }),
  ).toBeVisible();
  // Production's root: six sections of 14 numbered and 26 bulleted items.
  await expect(article.locator("ol > li")).toHaveCount(14);
  await expect(article.locator("ul > li")).toHaveCount(26);

  const [docx] = await Promise.all([
    page.waitForEvent("download"),
    article
      .getByRole("link", { name: "Download meeting-notes-template.docx" })
      .click(),
  ]);
  expect(docx.suggestedFilename()).toBe("meeting-notes-template.docx");
  expect((await readFile(await docx.path())).length).toBe(122_277);

  await nav.getByRole("link", { name: subpage }).click();
  await expect(page).toHaveURL(/\/playbook\?page=/);
  await expect(
    article.getByRole("heading", { level: 2, name: subpage }),
  ).toBeVisible();
  // Thirteen subheadings, and fifteen bullets nested one level down.
  await expect(article.getByRole("heading", { level: 4 })).toHaveCount(13);
  await expect(article.locator("ul ul > li")).toHaveCount(15);

  await page.reload();
  await expect(article.locator("ul ul > li")).toHaveCount(15);
});
