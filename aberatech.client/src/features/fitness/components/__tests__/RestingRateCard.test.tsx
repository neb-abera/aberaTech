// @vitest-environment jsdom
/**
 * The measured resting rate on the Data tab: each test is logged with its
 * date, the newest is in use, and each has its own remove button.
 */

import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { reads } from "../../../../test/reads";
import RestingRateCard from "../RestingRateCard";

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

const two = [
  { id: "rate-2", date: "2026-11-02", kcalPerDay: 1800 },
  { id: "rate-1", date: "2026-05-01", kcalPerDay: 1750 },
];

describe("RestingRateCard", () => {
  it("lists every test and says the newest is in use", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(json(two));
    render(<RestingRateCard onSaved={() => {}} />);

    await screen.findByText(reads("2026-11-02: 1,800 kcal a day, in use"));
    screen.getByText(reads("2026-05-01: 1,750 kcal a day"));
  });

  it("logs a test with its date and rate, then reloads", async () => {
    const fetch = vi
      .spyOn(globalThis, "fetch")
      .mockResolvedValueOnce(json([]))
      .mockResolvedValueOnce(json({ id: "rate-2" }))
      .mockResolvedValueOnce(json(two));
    const onSaved = vi.fn();
    render(<RestingRateCard onSaved={onSaved} />);

    fireEvent.change(screen.getByLabelText("Test date"), {
      target: { value: "2026-11-02" },
    });
    fireEvent.change(screen.getByLabelText("Resting rate (kcal a day)"), {
      target: { value: "1,800" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Save rate" }));

    await waitFor(() => expect(onSaved).toHaveBeenCalledOnce());
    const [url, init] = fetch.mock.calls[1];
    expect(url).toBe("/api/fitness/resting-rates");
    expect(JSON.parse(String((init as RequestInit).body))).toEqual({
      date: "2026-11-02",
      kcalPerDay: 1800,
    });
    await screen.findByText(reads("2026-11-02: 1,800 kcal a day, in use"));
  });

  it("keeps the tests it shows when a later read fails", async () => {
    vi.spyOn(globalThis, "fetch")
      .mockResolvedValueOnce(json(two))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(json({}, 500));
    render(<RestingRateCard onSaved={() => {}} />);

    fireEvent.click(
      await screen.findByRole("button", {
        name: "Remove the resting rate of 2026-05-01",
      }),
    );

    await screen.findByText(/^The resting rates could not be read\./);
    screen.getByText(reads("2026-11-02: 1,800 kcal a day, in use"));
  });

  it("refuses a rate that is not a number before sending anything", async () => {
    const fetch = vi.spyOn(globalThis, "fetch").mockResolvedValue(json([]));
    render(<RestingRateCard onSaved={() => {}} />);

    fireEvent.change(screen.getByLabelText("Resting rate (kcal a day)"), {
      target: { value: "low" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Save rate" }));

    await screen.findByText("The resting rate must be a number of kcal a day.");
    expect(fetch).toHaveBeenCalledTimes(1);
  });

  it("shows why the server refused a rate", async () => {
    vi.spyOn(globalThis, "fetch")
      .mockResolvedValueOnce(json([]))
      .mockResolvedValueOnce(
        new Response("A resting rate is 800 to 4,000 kcal a day.", {
          status: 400,
        }),
      );
    render(<RestingRateCard onSaved={() => {}} />);

    fireEvent.change(screen.getByLabelText("Resting rate (kcal a day)"), {
      target: { value: "180" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Save rate" }));

    await screen.findByText(/A resting rate is 800 to 4,000 kcal a day/);
  });

  it("removes a test with its own button", async () => {
    const fetch = vi
      .spyOn(globalThis, "fetch")
      .mockResolvedValueOnce(json(two))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(json([two[1]]));
    render(<RestingRateCard onSaved={() => {}} />);

    fireEvent.click(
      await screen.findByRole("button", {
        name: "Remove the resting rate of 2026-11-02",
      }),
    );

    await waitFor(() =>
      expect(fetch.mock.calls[1][0]).toBe("/api/fitness/resting-rates/rate-2"),
    );
    expect((fetch.mock.calls[1][1] as RequestInit).method).toBe("DELETE");
    await screen.findByText(reads("2026-05-01: 1,750 kcal a day, in use"));
  });

  it("keeps a test the server would not remove and says why", async () => {
    vi.spyOn(globalThis, "fetch")
      .mockResolvedValueOnce(json(two))
      .mockResolvedValueOnce(
        new Response("No rate has that id.", { status: 404 }),
      );
    const onSaved = vi.fn();
    render(<RestingRateCard onSaved={onSaved} />);

    fireEvent.click(
      await screen.findByRole("button", {
        name: "Remove the resting rate of 2026-11-02",
      }),
    );

    await screen.findByRole("alert");
    screen.getByText("No rate has that id.");
    screen.getByText(reads("2026-11-02: 1,800 kcal a day, in use"));
    expect(onSaved).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole("button", { name: "Close" }));
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("still takes a test when the list cannot be read", async () => {
    const fetch = vi
      .spyOn(globalThis, "fetch")
      .mockRejectedValueOnce(new TypeError("offline"))
      .mockResolvedValueOnce(json({ id: "rate-2" }))
      .mockResolvedValueOnce(json(two));
    render(<RestingRateCard onSaved={() => {}} />);
    await waitFor(() => expect(fetch).toHaveBeenCalledOnce());

    fireEvent.change(screen.getByLabelText("Resting rate (kcal a day)"), {
      target: { value: "1800" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Save rate" }));

    await screen.findByText(reads("2026-11-02: 1,800 kcal a day, in use"));
  });
});
