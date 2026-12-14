// @vitest-environment jsdom
/**
 * The phone drawer is the whole navigation on a small screen, so it opening at
 * all is the thing to protect. MUI 9 throws when a MenuItem renders outside a
 * Menu or MenuList, and a throw here unmounts the entire app — the white
 * screen — rather than breaking one control.
 */

import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { MemoryRouter } from "react-router";
import {
  afterEach,
  beforeAll,
  beforeEach,
  describe,
  expect,
  it,
  vi,
} from "vitest";
import { resetAccountProbeForTests } from "../../hooks/useAccount";
import {
  guides,
  label,
  ownerGroups,
  ownerMenuLabel,
  ownerPages,
  projects,
} from "../../site/sections";
import { phoneOnly } from "../../test/computedStyle";
import AppTheme from "../../theme/AppTheme";
import AppAppBar from "../AppAppBar";

// Without vitest globals, testing-library cannot register its own cleanup.
afterEach(cleanup);

function mount(entry = "/") {
  return render(
    <MemoryRouter initialEntries={[entry]}>
      <AppTheme>
        <AppAppBar />
      </AppTheme>
    </MemoryRouter>,
  );
}

/** The account probe's answer for the next mount. */
function account(signedIn: boolean) {
  resetAccountProbeForTests();
  const fetchMock = vi
    .fn()
    .mockResolvedValue(new Response(JSON.stringify({ signedIn })));
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

beforeEach(() => {
  account(false);
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

// Same rehearsal as PlannerBoard.mobile: the worker's first MUI mount, first
// role query and first click each pay a one-time emotion/jsdom cost that
// under CI load blows the first test's 5s budget. Paying it here, outside any
// timed test, leaves every test starting from warm caches.
beforeAll(() => {
  mount();
  fireEvent.click(
    screen.getByRole("button", { name: "Menu button", ...phoneOnly }),
  );
  cleanup();
}, 30_000);

describe("the phone drawer", () => {
  it("opens without crashing, listing every guide and project", () => {
    mount();

    fireEvent.click(
      screen.getByRole("button", { name: "Menu button", ...phoneOnly }),
    );

    for (const entry of [...guides, ...projects]) {
      expect(screen.getByRole("menuitem", { name: label(entry) })).toBeTruthy();
    }
  });

  it("links each entry to its page", () => {
    mount();

    fireEvent.click(
      screen.getByRole("button", { name: "Menu button", ...phoneOnly }),
    );

    for (const entry of [...guides, ...projects]) {
      const item = screen.getByRole("menuitem", { name: label(entry) });
      expect(item.getAttribute("href")).toBe(entry.to);
    }
  });
});

describe("the account controls", () => {
  it("offers sign-in to a visitor, returning to the page they were on, and no Links entry", async () => {
    account(false);
    mount("/guides?x=1");

    const signIn = await screen.findByRole("link", { name: "Sign in" });
    expect(signIn.getAttribute("href")).toBe(
      "/api/scheduling/admin/sign-in?returnUrl=%2Fguides%3Fx%3D1",
    );
    expect(screen.queryByRole("link", { name: "Bookmarks" })).toBeNull();
    expect(screen.queryByRole("link", { name: "Career plan" })).toBeNull();
    expect(screen.queryByRole("link", { name: "Dev box" })).toBeNull();
    expect(screen.queryByRole("link", { name: "Calendar alerts" })).toBeNull();
    expect(
      screen.queryByRole("link", { name: "Dates and countdowns" }),
    ).toBeNull();
    expect(screen.queryByRole("link", { name: "Network" })).toBeNull();
    expect(
      screen.queryByRole("link", { name: "Leadership playbook" }),
    ).toBeNull();

    fireEvent.click(
      screen.getByRole("button", { name: "Menu button", ...phoneOnly }),
    );
    expect(screen.getByRole("menuitem", { name: "Sign in" })).toBeTruthy();
    expect(screen.queryByRole("menuitem", { name: "Bookmarks" })).toBeNull();
    expect(screen.queryByRole("menuitem", { name: "Career plan" })).toBeNull();
    expect(screen.queryByRole("menuitem", { name: "Dev box" })).toBeNull();
    expect(
      screen.queryByRole("menuitem", { name: "Calendar alerts" }),
    ).toBeNull();
  });

  it("puts the owner's pages under one menu in the bar, and a way out", async () => {
    const fetchMock = account(true);
    mount("/dates");

    const button = await screen.findByRole("button", { name: ownerMenuLabel });
    expect(button.getAttribute("aria-haspopup")).toBe("menu");
    expect(button.getAttribute("aria-expanded")).toBe("false");
    // Flat in the bar no longer: nothing but the menu button until it opens.
    expect(screen.queryByRole("link", { name: "Bookmarks" })).toBeNull();
    expect(screen.queryByRole("link", { name: "Marksmanship" })).toBeNull();
    expect(screen.queryByRole("link", { name: "Sign in" })).toBeNull();

    fireEvent.click(button);
    expect(button.getAttribute("aria-expanded")).toBe("true");
    const menu = screen.getByRole("menu", { name: ownerMenuLabel });
    for (const page of ownerPages) {
      const item = within(menu).getByRole("menuitem", { name: page.label });
      expect(item.getAttribute("href")).toBe(page.to);
      expect(item.getAttribute("aria-current")).toBe(
        page.to === "/dates" ? "page" : null,
      );
    }
    expect(
      within(menu)
        .getByRole("menuitem", { name: "Marksmanship" })
        .getAttribute("href"),
    ).toBe("/marksmanship");
    // Grouped under headings, which are not entries.
    for (const group of ownerGroups) {
      expect(within(menu).getByText(group.heading)).toBeTruthy();
      expect(
        within(menu).queryByRole("menuitem", { name: group.heading }),
      ).toBeNull();
    }
    fireEvent.keyDown(menu, { key: "Escape" });
    await waitFor(() => {
      expect(button.getAttribute("aria-expanded")).toBe("false");
    });

    fireEvent.click(
      screen.getByRole("button", { name: "Menu button", ...phoneOnly }),
    );
    for (const page of ownerPages) {
      expect(
        screen.getByRole("menuitem", { name: page.label }).getAttribute("href"),
      ).toBe(page.to);
    }

    const reload = vi.fn();
    Object.defineProperty(window, "location", {
      configurable: true,
      value: { ...window.location, reload },
    });
    fireEvent.click(screen.getByRole("menuitem", { name: "Sign out" }));

    await waitFor(() => {
      expect(reload).toHaveBeenCalledTimes(1);
    });
    const [url, options] =
      fetchMock.mock.calls[fetchMock.mock.calls.length - 1];
    expect(String(url)).toBe("/api/scheduling/admin/sign-out");
    expect(options?.method).toBe("POST");
  });
});
