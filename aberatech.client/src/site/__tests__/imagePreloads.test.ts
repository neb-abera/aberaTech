import { describe, expect, it } from "vitest";
import { dropRepeatedPreloads } from "../imagePreloads";
import { headFor, heroAvatar } from "../meta";

/** What React's server render writes for the avatar, copied from a build. */
const fromReact = `<link rel="preload" as="image" imageSrcSet="${heroAvatar.srcSet}" imageSizes="${heroAvatar.sizes}" fetchPriority="high"/>`;
const image = `<img alt="Neb Abera" src="${heroAvatar.src}" srcSet="${heroAvatar.srcSet}"/>`;

describe("image preloads in a prerendered page", () => {
  it("drops the preload React wrote for the avatar the home page's head already preloads", () => {
    const markup = dropRepeatedPreloads(
      headFor("/"),
      `${fromReact}<main>${image}</main>`,
    );

    expect(markup).toBe(`<main>${image}</main>`);
  });

  it("keeps a preload the head does not hold", () => {
    const markup = `${fromReact}<main>${image}</main>`;

    expect(dropRepeatedPreloads(headFor("/guides"), markup)).toBe(markup);
  });

  it("keeps a preload of other files", () => {
    const other =
      '<link rel="preload" as="image" href="/assets/banner.webp" fetchPriority="high"/>';

    expect(dropRepeatedPreloads(headFor("/"), `${other}<main></main>`)).toBe(
      `${other}<main></main>`,
    );
  });

  it("matches a preload that names one file by its href", () => {
    const head = '<link rel="preload" as="image" href="/assets/banner.webp" />';
    const body =
      '<link rel="preload" as="image" href="/assets/banner.webp" fetchPriority="high"/>';

    expect(dropRepeatedPreloads(head, `${body}<main></main>`)).toBe(
      "<main></main>",
    );
  });

  it("leaves every other link alone", () => {
    const markup =
      '<link rel="stylesheet" href="/a.css"/><link rel="modulepreload" href="/a.js"/>';

    expect(dropRepeatedPreloads(headFor("/"), markup)).toBe(markup);
  });
});
