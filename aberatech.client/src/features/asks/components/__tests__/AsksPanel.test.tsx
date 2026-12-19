// @vitest-environment jsdom
/**
 * The Needs you page from two chairs. A visitor gets a sign-in button. The
 * owner sees each open ask as one line: the action, the session as a link,
 * and the machine. Done takes the line away at once and clears it on the
 * server. A refused clear brings it back and says so. An ask a session
 * cleared leaves at the next read.
 */

import {
  act,
  cleanup,
  fireEvent,
  render,
  screen,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { respond } from "../../../../test/fakeFetch";
import { age } from "../../core/api";
import AsksPanel from "../AsksPanel";

let fetchMock: ReturnType<typeof vi.fn>;

const ask = (over: Record<string, unknown> = {}) => ({
  id: "a1",
  session: "iPhone test: body composition trend row",
  sessionId: "local_1",
  machine: "MacBook",
  action: "Approve full-screen control on the MacBook",
  link: "https://claude.ai/code/session_1",
  createdAt: new Date(Date.now() - 4 * 60000).toISOString(),
  expiresAt: new Date(Date.now() + 26 * 60000).toISOString(),
  ...over,
});

const settle = async () => {
  await act(async () => {
    await Promise.resolve();
    await Promise.resolve();
    await Promise.resolve();
  });
};

beforeEach(() => {
  fetchMock = vi.fn();
  vi.stubGlobal("fetch", fetchMock);
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  vi.useRealTimers();
});

describe("AsksPanel", () => {
  it("asks a visitor to sign in", async () => {
    fetchMock.mockResolvedValue(respond(401, {}));
    render(<AsksPanel />);
    await settle();
    expect(screen.getByText(/Sign in to see it/)).toBeTruthy();
  });

  it("shows each open ask as one line with its session link and machine", async () => {
    fetchMock.mockResolvedValue(respond(200, { asks: [ask()] }));
    render(<AsksPanel />);
    await settle();
    expect(
      screen.getByText("Approve full-screen control on the MacBook"),
    ).toBeTruthy();
    const link = screen.getByRole("link", {
      name: "iPhone test: body composition trend row",
    });
    expect(link.getAttribute("href")).toBe("https://claude.ai/code/session_1");
    expect(screen.getByText(/MacBook · 4 min/)).toBeTruthy();
  });

  it("says so when no session needs him", async () => {
    fetchMock.mockResolvedValue(respond(200, { asks: [] }));
    render(<AsksPanel />);
    await settle();
    expect(screen.getByText("No session needs you.")).toBeTruthy();
  });

  it("takes an ask away at once on Done and clears it on the server", async () => {
    let answer: (value: unknown) => void = () => {};
    fetchMock
      .mockResolvedValueOnce(respond(200, { asks: [ask()] }))
      .mockImplementationOnce(
        () => new Promise((resolve) => (answer = resolve)),
      );
    render(<AsksPanel />);
    await settle();
    fireEvent.click(screen.getByRole("button", { name: "Done" }));
    expect(screen.queryByText(/Approve full-screen control/)).toBeNull();
    expect(fetchMock).toHaveBeenLastCalledWith(
      "/api/asks/a1",
      expect.objectContaining({ method: "DELETE" }),
    );
    answer(respond(204, null));
    await settle();
    expect(screen.getByText("No session needs you.")).toBeTruthy();
  });

  it("brings an ask back and says so when the clear is refused", async () => {
    fetchMock
      .mockResolvedValueOnce(respond(200, { asks: [ask()] }))
      .mockResolvedValueOnce(respond(500, {}))
      .mockResolvedValueOnce(respond(200, { asks: [ask()] }));
    render(<AsksPanel />);
    await settle();
    fireEvent.click(screen.getByRole("button", { name: "Done" }));
    await settle();
    await settle();
    expect(screen.getByText(/was not cleared/)).toBeTruthy();
    expect(
      screen.getByText("Approve full-screen control on the MacBook"),
    ).toBeTruthy();
  });

  it("drops an ask a session cleared at the next read", async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    fetchMock
      .mockResolvedValueOnce(respond(200, { asks: [ask()] }))
      .mockResolvedValueOnce(respond(200, { asks: [] }));
    render(<AsksPanel />);
    await settle();
    expect(screen.getByText(/Approve full-screen control/)).toBeTruthy();
    await act(async () => {
      vi.advanceTimersByTime(15000);
    });
    await settle();
    expect(screen.getByText("No session needs you.")).toBeTruthy();
  });
});

describe("age", () => {
  const now = Date.parse("2026-12-19T21:00:00Z");
  it.each([
    ["2026-12-19T21:00:20Z", "now"],
    ["2026-12-19T20:56:00Z", "4 min"],
    ["2026-12-19T20:00:00Z", "1 h"],
    ["2026-12-19T18:55:00Z", "2 h 5 min"],
  ])("%s is %s", (from, expected) => {
    expect(age(from, now)).toBe(expected);
  });
});
