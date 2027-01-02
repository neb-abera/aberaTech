// @vitest-environment jsdom
/**
 * DXA scans on the Data tab: a scan is logged with its date and body fat, the
 * offset shows its arithmetic, and each scan has its own remove button.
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
import DxaScansCard from "../DxaScansCard";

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

const calibrated = {
  scans: [{ id: "scan-1", date: "2026-12-12", bodyFatPercent: 22.4 }],
  offset: {
    scanDate: "2026-12-12",
    dxaPercent: 22.4,
    scaleDate: "2026-12-12",
    scalePercent: 19.1,
    points: 3.3,
  },
};

describe("DxaScansCard", () => {
  it("shows the offset as DXA minus the scale, with both readings and dates", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(json(calibrated));
    render(<DxaScansCard onSaved={() => {}} />);

    expect(
      (await screen.findByTestId("body-fat-offset")).textContent,
    ).toContain(
      "Offset +3.3 points: DXA 22.4% on 2026-12-12 minus the scale's 19.1% on 2026-12-12.",
    );
    expect(screen.getByText(reads("2026-12-12: 22.4% body fat"))).toBeTruthy();
  });

  it("says the scale is shown as it reads when no scan is logged", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(
      json({ scans: [], offset: null }),
    );
    render(<DxaScansCard onSaved={() => {}} />);

    expect(
      (await screen.findByTestId("body-fat-offset")).textContent,
    ).toContain(
      "No scan logged. The scale's readings are shown as the scale gives them.",
    );
  });

  it("does not say no scan is logged when the read failed", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(json({}, 500));
    render(<DxaScansCard onSaved={() => {}} />);

    await screen.findByText(/^The scans could not be read\./);
    expect(screen.queryByText(/No scan logged/)).toBeNull();
  });

  it("logs a scan with the date and body fat typed, then reloads", async () => {
    const fetch = vi
      .spyOn(globalThis, "fetch")
      .mockResolvedValueOnce(json({ scans: [], offset: null }))
      .mockResolvedValueOnce(json({ id: "scan-1" }))
      .mockResolvedValueOnce(json(calibrated));
    const onSaved = vi.fn();
    render(<DxaScansCard onSaved={onSaved} />);

    fireEvent.change(screen.getByLabelText("Scan date"), {
      target: { value: "2026-12-12" },
    });
    fireEvent.change(screen.getByLabelText("Body fat (%)"), {
      target: { value: "22.4" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Save scan" }));

    await waitFor(() => expect(onSaved).toHaveBeenCalledOnce());
    const [url, init] = fetch.mock.calls[1];
    expect(url).toBe("/api/fitness/dxa-scans");
    expect(JSON.parse(String((init as RequestInit).body))).toEqual({
      date: "2026-12-12",
      bodyFatPercent: 22.4,
      weightKg: null,
    });
    expect(
      (await screen.findByTestId("body-fat-offset")).textContent,
    ).toContain("Offset +3.3 points");
  });

  it("logs the scan's total mass in kg and lists it in kg", async () => {
    const fetch = vi
      .spyOn(globalThis, "fetch")
      .mockResolvedValueOnce(json({ scans: [], offset: null }))
      .mockResolvedValueOnce(json({ id: "scan-1" }))
      .mockResolvedValueOnce(
        json({
          scans: [
            {
              id: "scan-1",
              date: "2026-12-12",
              bodyFatPercent: 24,
              weightKg: 80.014,
            },
          ],
          offset: null,
        }),
      );
    render(<DxaScansCard onSaved={vi.fn()} />);

    fireEvent.change(screen.getByLabelText("Scan date"), {
      target: { value: "2026-12-12" },
    });
    fireEvent.change(screen.getByLabelText("Body fat (%)"), {
      target: { value: "24" },
    });
    fireEvent.change(screen.getByLabelText("Scan weight (kg)"), {
      target: { value: "80" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Save scan" }));

    expect(
      await screen.findByText(reads("2026-12-12: 24.0% body fat, 80 kg")),
    ).toBeTruthy();
    const body = JSON.parse(
      String((fetch.mock.calls[1][1] as RequestInit).body),
    );
    expect(body.weightKg).toBeCloseTo(80, 3);
  });

  it("refuses a body fat that is not a number before sending anything", async () => {
    const fetch = vi
      .spyOn(globalThis, "fetch")
      .mockResolvedValue(json({ scans: [], offset: null }));
    render(<DxaScansCard onSaved={() => {}} />);
    await screen.findByTestId("body-fat-offset");

    fireEvent.change(screen.getByLabelText("Body fat (%)"), {
      target: { value: "twenty" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Save scan" }));

    expect(
      await screen.findByText("Body fat must be a number of percent."),
    ).toBeTruthy();
    expect(fetch).toHaveBeenCalledTimes(1);
  });

  it("removes a scan with its own button", async () => {
    const fetch = vi
      .spyOn(globalThis, "fetch")
      .mockResolvedValueOnce(json(calibrated))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(json({ scans: [], offset: null }));
    render(<DxaScansCard onSaved={() => {}} />);

    fireEvent.click(
      await screen.findByRole("button", {
        name: "Remove the scan of 2026-12-12",
      }),
    );

    await waitFor(() =>
      expect(fetch.mock.calls[1][0]).toBe("/api/fitness/dxa-scans/scan-1"),
    );
    expect((fetch.mock.calls[1][1] as RequestInit).method).toBe("DELETE");
  });
});
