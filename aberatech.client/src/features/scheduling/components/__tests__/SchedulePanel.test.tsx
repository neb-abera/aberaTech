// @vitest-environment jsdom
import {
  act,
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { MyPlace, ScheduleState } from "../../core/types";
import SchedulePanel from "../SchedulePanel";

// The page against a server the test changes between polls: what a visitor
// reads when the host calls them, when the queue closes, when a time goes,
// and when a request fails.

const slot = (startsAt: string) => ({
  startsAt,
  endsAt: new Date(Date.parse(startsAt) + 900_000).toISOString(),
  minutes: 15,
});

const slots = (dates: string[], selected: string): ScheduleState => ({
  mode: "slots",
  hostName: "Neb Abera",
  viewerZoneId: "UTC",
  slots: [slot(`${selected}T15:00:00Z`)],
  queue: null,
  availableDates: dates,
  selectedDate: selected,
  consentDisclosure: "Disclosure.",
});

const queue: ScheduleState = {
  mode: "queue",
  hostName: "Neb Abera",
  viewerZoneId: "UTC",
  slots: [],
  queue: {
    name: "Office hours",
    waiting: 1,
    nextStartsAt: "2027-01-12T15:00:00Z",
    closesAt: "2027-01-12T22:00:00Z",
    estimatedStartIfYouJoin: "2027-01-12T15:15:00Z",
    acceptingJoins: true,
  },
  availableDates: null,
  selectedDate: null,
  consentDisclosure: "Queue disclosure.",
};

const waiting: MyPlace = {
  id: "a",
  position: 1,
  ahead: 0,
  state: "Waiting",
  projectedStart: "2027-01-12T15:00:00Z",
  minutesAway: 10,
  beyondClose: false,
  texts: false,
};

type Answer = { status?: number; body?: unknown } | "offline";

/** What each route answers now. A test changes it and polls. */
let server: {
  state: Answer;
  place: Answer;
  join: Answer;
  leave: Answer;
  book: Answer;
};
let requests: string[];
/** The browser id on each write. */
let writers: (string | null)[];

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["setInterval", "clearInterval"] });
  localStorage.clear();
  sessionStorage.clear();
  Element.prototype.scrollIntoView = () => {};
  requests = [];
  writers = [];
  server = {
    state: { body: queue },
    place: { status: 404 },
    join: { body: { id: "a" } },
    leave: { status: 204 },
    book: { status: 409, body: { error: "That time was just taken." } },
  };
  vi.stubGlobal("fetch", async (url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    requests.push(`${method} ${url}`);
    if (method !== "GET")
      writers.push(new Headers(init?.headers).get("X-Schedule-Browser"));
    const answer = url.includes("/state")
      ? server.state
      : url.endsWith("/book")
        ? server.book
        : method === "POST"
          ? server.join
          : method === "DELETE"
            ? server.leave
            : server.place;
    if (answer === "offline") throw new TypeError("Failed to fetch");
    const { status = 200, body } = answer;
    return new Response(body === undefined ? null : JSON.stringify(body), {
      status,
    });
  });
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  vi.useRealTimers();
});

const poll = () =>
  act(async () => {
    await vi.advanceTimersByTimeAsync(15_000);
  });

const show = () =>
  act(async () => {
    render(<SchedulePanel />);
  });

const inLine = async (place: MyPlace) => {
  localStorage.setItem("aberatech.scheduling.entry", "a");
  server.place = { body: place };
  await show();
};

const joinAs = async (name: string) => {
  fireEvent.change(screen.getByLabelText(/Your name/), {
    target: { value: name },
  });
  await act(async () => {
    fireEvent.click(screen.getByRole("button", { name: "Join the queue" }));
  });
};

const bookAs = async (name: string) => {
  const dialog = screen.getByRole("dialog");
  fireEvent.change(screen.getByLabelText(/Your name/), {
    target: { value: name },
  });
  fireEvent.change(screen.getByLabelText(/Email/), {
    target: { value: "ada@example.com" },
  });
  await act(async () => {
    fireEvent.submit(dialog.querySelector("form") as HTMLFormElement);
  });
};

describe("a place in the queue", () => {
  it("tells the person the host has called, who may have no texts", async () => {
    await inLine(waiting);
    expect(screen.getByText("You are next.")).toBeTruthy();

    server.place = { body: { ...waiting, state: "Serving" } };
    await poll();

    expect(screen.getByText(/You are up now/)).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Join the queue" })).toBeNull();
  });

  it("tells a waiting person that the queue closed", async () => {
    await inLine(waiting);

    server.state = { body: slots(["2027-01-13"], "2027-01-13") };
    server.place = { status: 404 };
    await poll();

    expect(
      screen.getByText(/The queue closed before I reached you/),
    ).toBeTruthy();
    expect(screen.getByRole("button", { name: /3:00/ })).toBeTruthy();
  });

  it("says nothing about a closed queue to somebody who left it, or was seen", async () => {
    await inLine(waiting);
    server.place = { body: { ...waiting, state: "Done" } };
    await poll();
    server.state = { body: slots(["2027-01-13"], "2027-01-13") };
    server.place = { status: 404 };
    await poll();
    expect(screen.queryByText(/The queue closed/)).toBeNull();
  });

  it("does not offer the form again when the place cannot be read after joining", async () => {
    await show();
    // A room behind one address spends the reads budget, so the place
    // answers 429 although the join went through.
    server.place = { status: 429 };
    await joinAs("Ada");

    expect(screen.queryByRole("button", { name: "Join the queue" })).toBeNull();
    expect(screen.getByText(/You are in the queue/)).toBeTruthy();

    server.place = { body: waiting };
    await poll();
    expect(screen.getByText("You are next.")).toBeTruthy();
  });

  it("keeps the place and says so when leaving fails", async () => {
    await inLine(waiting);
    server.leave = "offline";
    await act(async () => {
      fireEvent.click(screen.getByRole("button", { name: "Leave the queue" }));
    });
    expect(screen.getByText(/Could not reach the site/)).toBeTruthy();
    expect(screen.getByText("You are next.")).toBeTruthy();
    expect(localStorage.getItem("aberatech.scheduling.entry")).toBe("a");

    server.leave = { status: 204 };
    server.place = { status: 404 };
    await act(async () => {
      fireEvent.click(screen.getByRole("button", { name: "Leave the queue" }));
    });
    expect(screen.getByRole("button", { name: "Join the queue" })).toBeTruthy();
    expect(screen.queryByText(/The queue closed/)).toBeNull();
  });

  it.each([
    ["offline" as const, /Could not reach the site/],
    [{ status: 429 }, /Too many attempts/],
    [
      {
        status: 409,
        body: { error: "The queue is full for today." },
      },
      /The queue is full for today/,
    ],
  ])("says why a join did not go through: %j", async (answer, says) => {
    await show();
    server.join = answer;
    await joinAs("Ada");
    expect(screen.getByText(says)).toBeTruthy();
    expect((screen.getByLabelText(/Your name/) as HTMLInputElement).value).toBe(
      "Ada",
    );
  });
});

describe("booking a time", () => {
  beforeEach(() => {
    server.state = { body: slots(["2027-01-13", "2027-01-14"], "2027-01-13") };
  });

  const choose = () =>
    act(async () => {
      fireEvent.click(screen.getByRole("button", { name: /3:00/ }));
    });

  it("keeps the chosen day in the dialog when the page moves to another day", async () => {
    await show();
    await choose();
    expect(screen.getByRole("dialog").textContent).toContain(
      "Wednesday, January 13 at 3:00 PM",
    );

    // An earlier day opens up while the form is being filled in.
    server.state = {
      body: slots(["2027-01-12", "2027-01-13"], "2027-01-12"),
    };
    await poll();
    expect(screen.getByRole("dialog").textContent).toContain(
      "Wednesday, January 13 at 3:00 PM",
    );
  });

  it.each([
    ["offline" as const, /Could not reach the site/],
    [{ status: 429 }, "Too many attempts. Please wait a minute and try again."],
    [
      { status: 409, body: { error: "That time was just taken." } },
      /That time was just taken/,
    ],
  ])("says why a booking did not go through: %j", async (answer, says) => {
    await show();
    await choose();
    server.book = answer;
    await bookAs("Ada");
    expect(screen.getByText(says)).toBeTruthy();
    expect((screen.getByLabelText(/Your name/) as HTMLInputElement).value).toBe(
      "Ada",
    );
    expect((screen.getByLabelText(/Email/) as HTMLInputElement).value).toBe(
      "ada@example.com",
    );
  });

  it("keeps the confirmation on the page when the host opens a queue", async () => {
    await show();
    await choose();
    server.book = {
      body: {
        id: "0f1d2c3b-4a59-4687-9a0b-1c2d3e4f5a6b",
        startsAt: "2027-01-13T15:00:00Z",
        endsAt: "2027-01-13T15:15:00Z",
        texted: false,
      },
    };
    server.state = { body: queue };
    await bookAs("Ada");
    await waitFor(() =>
      expect(screen.getByText(/Booked for Wed, Jan 13/)).toBeTruthy(),
    );
  });
});

describe("a schedule that cannot be read", () => {
  it("says so in words on the first load, and recovers on its own", async () => {
    server.state = "offline";
    await show();
    expect(screen.getByRole("alert").textContent).toContain(
      "Could not reach the site",
    );
    server.state = { body: queue };
    await poll();
    expect(screen.getByText("Office hours")).toBeTruthy();
  });

  it("keeps the page and a half-filled form when a later poll fails", async () => {
    await show();
    fireEvent.change(screen.getByLabelText(/Your name/), {
      target: { value: "Ada" },
    });
    server.state = "offline";
    await poll();
    expect(screen.getByText(/Could not refresh the schedule/)).toBeTruthy();
    expect((screen.getByLabelText(/Your name/) as HTMLInputElement).value).toBe(
      "Ada",
    );
    server.state = { body: queue };
    await poll();
    expect(screen.queryByText(/Could not refresh the schedule/)).toBeNull();
  });
});

describe("the browser's own write limit", () => {
  it("sends one id on every write, and another browser sends another", async () => {
    await show();
    const join = async () => {
      fireEvent.change(screen.getByLabelText(/Your name/), {
        target: { value: "Ada" },
      });
      server.place = { body: waiting };
      await act(async () => {
        fireEvent.click(screen.getByRole("button", { name: "Join the queue" }));
      });
    };
    await join();
    await act(async () => {
      fireEvent.click(screen.getByRole("button", { name: "Leave the queue" }));
    });
    expect(writers).toHaveLength(2);
    expect(writers[0]).toMatch(/^[0-9a-f]{32}$/);
    expect(writers[1]).toBe(writers[0]);

    cleanup();
    localStorage.clear();
    await show();
    await join();
    expect(writers[2]).toMatch(/^[0-9a-f]{32}$/);
    expect(writers[2]).not.toBe(writers[0]);
  });
});
