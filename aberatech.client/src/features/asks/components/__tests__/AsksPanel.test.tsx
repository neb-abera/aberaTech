// @vitest-environment jsdom
/**
 * The Needs you page from two chairs. A visitor gets a sign-in button. The
 * owner sees each open ask as one line: the action, the session as a link,
 * and the machine. Done takes the line away at once and clears it on the
 * server. A refused clear brings it back and says so. An ask a session
 * cleared leaves at the next read. Delay, Seen, and Skip are each one tap
 * from the card, as on an alarm step.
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
import { age, delayChoices } from "../../core/api";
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

const last = <T,>(items: T[]): T => items[items.length - 1];
const lastCall = () => last(fetchMock.mock.calls);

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

  it("shows Done, Delay, Seen, and Skip on every open ask", async () => {
    fetchMock.mockResolvedValue(respond(200, { asks: [ask()] }));
    render(<AsksPanel />);
    await settle();
    for (const name of ["Done", "Delay", "Seen", "Skip"])
      expect(screen.getByRole("button", { name })).toBeTruthy();
  });

  it("marks an ask seen in one tap and keeps it listed without Seen", async () => {
    fetchMock
      .mockResolvedValueOnce(respond(200, { asks: [ask()] }))
      .mockResolvedValueOnce(respond(204, null));
    render(<AsksPanel />);
    await settle();
    fireEvent.click(screen.getByRole("button", { name: "Seen" }));
    await settle();
    expect(fetchMock).toHaveBeenLastCalledWith(
      "/api/asks/a1/seen",
      expect.objectContaining({ method: "POST" }),
    );
    expect(screen.getByText(/Approve full-screen control/)).toBeTruthy();
    expect(screen.getByText(/^Seen \d\d:\d\d$/)).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Seen" })).toBeNull();
  });

  it("delays an ask to the time he picks and shows it", async () => {
    fetchMock
      .mockResolvedValueOnce(respond(200, { asks: [ask()] }))
      .mockResolvedValueOnce(respond(204, null));
    render(<AsksPanel />);
    await settle();
    fireEvent.click(screen.getByRole("button", { name: "Delay" }));
    fireEvent.click(screen.getByRole("button", { name: /In 1 hour/ }));
    await settle();
    const [url, init] = lastCall();
    expect(url).toBe("/api/asks/a1/delay");
    const until = Date.parse(JSON.parse(init.body).until);
    expect(Math.abs(until - Date.now() - 3600000)).toBeLessThan(5000);
    expect(screen.getByText(/^Delayed to \d\d:\d\d$/)).toBeTruthy();
  });

  it("delays by the hours typed in Pick a time", async () => {
    fetchMock
      .mockResolvedValueOnce(respond(200, { asks: [ask()] }))
      .mockResolvedValueOnce(respond(204, null));
    render(<AsksPanel />);
    await settle();
    fireEvent.click(screen.getByRole("button", { name: "Delay" }));
    fireEvent.click(screen.getByRole("button", { name: "Pick a time" }));
    fireEvent.change(screen.getByLabelText("Delay by"), {
      target: { value: "30" },
    });
    expect(screen.getByText("0.1 to 24 h")).toBeTruthy();
    fireEvent.change(screen.getByLabelText("Delay by"), {
      target: { value: "1.5" },
    });
    fireEvent.click(last(screen.getAllByRole("button", { name: "Delay" })));
    await settle();
    const [, init] = lastCall();
    const until = Date.parse(JSON.parse(init.body).until);
    expect(Math.abs(until - Date.now() - 5400000)).toBeLessThan(5000);
  });

  it("skips in one tap, then sends an optional reason", async () => {
    fetchMock
      .mockResolvedValueOnce(respond(200, { asks: [ask()] }))
      .mockResolvedValueOnce(respond(204, null))
      .mockResolvedValueOnce(respond(204, null));
    render(<AsksPanel />);
    await settle();
    fireEvent.click(screen.getByRole("button", { name: "Skip" }));
    await settle();
    expect(fetchMock).toHaveBeenLastCalledWith(
      "/api/asks/a1/skip",
      expect.objectContaining({ body: JSON.stringify({ reason: null }) }),
    );
    expect(
      screen.queryByText("Approve full-screen control on the MacBook"),
    ).toBeNull();
    fireEvent.change(screen.getByLabelText(/Reason for the session/), {
      target: { value: "Use the simulator" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Send" }));
    await settle();
    expect(fetchMock).toHaveBeenLastCalledWith(
      "/api/asks/a1/skip",
      expect.objectContaining({
        body: JSON.stringify({ reason: "Use the simulator" }),
      }),
    );
    expect(screen.queryByText(/Skipped:/)).toBeNull();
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

describe("delayChoices", () => {
  const at = (h: number, m = 0) => new Date(2026, 11, 20, h, m);
  const labels = (d: Date) => delayChoices(d).map((c) => c.label);
  it("offers this evening while 18:00 is over an hour away", () => {
    expect(labels(at(15, 10))).toEqual([
      "In 1 hour",
      "This evening",
      "Tomorrow morning",
    ]);
    expect(labels(at(17, 30))).toEqual(["In 1 hour", "Tomorrow morning"]);
  });
  it("offers this morning before 08:00, always within a day", () => {
    expect(labels(at(6))).toEqual([
      "In 1 hour",
      "This evening",
      "This morning",
    ]);
    for (const h of [0, 7, 8, 12, 23]) {
      for (const c of delayChoices(at(h, 59)))
        expect(c.until.getTime() - at(h, 59).getTime()).toBeLessThanOrEqual(
          24 * 3600000,
        );
    }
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
