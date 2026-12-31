// @vitest-environment jsdom
import { act, cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import AdminPanel from "../AdminPanel";

// The host's page when Google stops answering for his calendar. Nothing else
// on the site tells him: the booking page goes on offering times.

const answers: Record<string, unknown> = {
  "/api/scheduling/admin/queue": {
    sessionId: null,
    name: null,
    open: false,
    closesAt: null,
    entries: [],
  },
  "/api/scheduling/admin/messages": { upcoming: [], recent: [] },
};

const show = async (problem: string | null) => {
  vi.stubGlobal("fetch", async (url: string) => {
    const body = url.endsWith("/calendar")
      ? {
          connected: true,
          email: "host@example.test",
          calendarId: "primary",
          problem,
        }
      : (answers[url] ??
        (url.includes("/admin/me") || url.includes("account")
          ? { configured: true, signedIn: true, email: "host@example.test" }
          : null));
    return new Response(body === null ? null : JSON.stringify(body), {
      status: body === null ? 404 : 200,
    });
  });
  await act(async () => {
    render(<AdminPanel />);
  });
  await screen.findByText("Google calendar");
};

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

describe("the calendar notice", () => {
  it("says a refused connection leaves busy times open, and reconnects in one press", async () => {
    await show("refused");
    expect(
      screen.getByText(
        "Google no longer accepts this site's connection to your calendar, so times you are busy may be offered until you press Reconnect.",
      ),
    ).toBeTruthy();
    expect(
      screen.getByRole("link", { name: "Reconnect" }).getAttribute("href"),
    ).toBe("/api/scheduling/admin/calendar/connect");
    expect(screen.queryByText(/are not offered here/)).toBeNull();
  });

  it("says a calendar that cannot be read leaves busy times open, and what to do", async () => {
    await show("unreadable");
    expect(
      screen.getByText(
        "Your Google calendar cannot be read right now, so times you are busy may be offered: press Reconnect if this is still here in ten minutes.",
      ),
    ).toBeTruthy();
    expect(screen.queryByText(/are not offered here/)).toBeNull();
  });

  it("says nothing while Google answers", async () => {
    await show(null);
    expect(screen.queryByText(/may be offered/)).toBeNull();
    expect(screen.getByText(/are not offered here/)).toBeTruthy();
  });
});
