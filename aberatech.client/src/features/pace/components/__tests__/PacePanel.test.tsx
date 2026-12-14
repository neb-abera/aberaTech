// @vitest-environment jsdom
/**
 * The pace page from three chairs. A visitor gets a sign-in button that
 * returns here and the console is never asked for data. The owner gets the
 * scale with his marks. An outage says so.
 */

import { act, cleanup, render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { afterEach, describe, expect, it, vi } from "vitest";
import { respond } from "../../../../test/fakeFetch";
import PacePanel from "../PacePanel";

const settle = async () => {
  await act(async () => {
    for (let i = 0; i < 6; i++) await Promise.resolve();
  });
};

function mount(answer: (url: string) => ReturnType<typeof respond>) {
  const fetchMock = vi.fn(async (url: string) => answer(String(url)));
  vi.stubGlobal("fetch", fetchMock);
  render(
    <MemoryRouter initialEntries={["/pace"]}>
      <PacePanel />
    </MemoryRouter>,
  );
  return fetchMock;
}

const me = (signedIn: boolean) => ({
  configured: true,
  signedIn,
  hevyApi: false,
  intervalsIcu: false,
});

const summary = {
  fieldTests: [
    {
      kind: "aet",
      activityId: "b",
      date: "2026-11-23",
      secPerKm: 497,
      averageHr: 158.5,
      driftPercent: 1.2,
      indoor: true,
      evidence: "",
    },
  ],
  efforts: [],
  trainingPaces: [],
};

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

describe("PacePanel", () => {
  it("gives a visitor a sign-in button and never asks for the data", async () => {
    const fetchMock = mount(() => respond(200, me(false)));
    await settle();
    expect(
      screen.getByText("Training data is personal. Sign in to see it."),
    ).toBeTruthy();
    expect(fetchMock.mock.calls.map(([url]) => String(url))).toEqual([
      "/api/fitness/me",
    ]);
  });

  it("draws the scale with the owner's newest aerobic test", async () => {
    mount((url) =>
      url.endsWith("/me") ? respond(200, me(true)) : respond(200, summary),
    );
    await settle();
    expect(
      screen.getByRole("img", { name: /Running pace scale/ }),
    ).toBeTruthy();
    expect(
      screen.getByText("Aerobic threshold test, Nov 23, 2026"),
    ).toBeTruthy();
    expect(screen.getByText("Marathon · 2:00:35 Kiptum")).toBeTruthy();
    expect(screen.getByText("Highway · 100 km/h")).toBeTruthy();
  });

  it("says so when the service does not answer", async () => {
    mount((url) =>
      url.endsWith("/me") ? respond(200, me(true)) : respond(503, {}),
    );
    await settle();
    expect(
      screen.getByText("The fitness service did not answer. Try a reload."),
    ).toBeTruthy();
  });
});
