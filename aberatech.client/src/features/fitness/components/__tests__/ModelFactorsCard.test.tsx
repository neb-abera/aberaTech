// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import ModelFactorsCard from "../ModelFactorsCard";

const factors = [
  {
    id: "ageing",
    name: "Ageing",
    effect: "Falls 0.7% a year past 34.",
    whenOff: "No ageing.",
    source: "WMA Age-Grading Tables (2023)",
    sourceUrl: "https://example.org/wma",
    on: true,
  },
  {
    id: "track-spikes",
    name: "Track spikes",
    effect: "2.4% faster.",
    whenOff: "Tables' time.",
    source: "Rodrigo-Carranza 2025",
    sourceUrl: null,
    on: false,
  },
];

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

describe("ModelFactorsCard", () => {
  it("names what is off, and one tap saves the switch and reloads", async () => {
    const fetchMock = vi.fn((url: string, init?: RequestInit) => {
      if (init?.method === "PATCH")
        return Promise.resolve(new Response(null, { status: 204 }));
      expect(url).toBe("/api/fitness/factors");
      return Promise.resolve(Response.json(factors));
    });
    vi.stubGlobal("fetch", fetchMock);
    const onChanged = vi.fn();

    render(<ModelFactorsCard onChanged={onChanged} />);

    expect(await screen.findByText("off: Track spikes")).toBeTruthy();
    fireEvent.click(screen.getByText("Model factors"));
    fireEvent.click(screen.getByRole("switch", { name: "Ageing" }));

    await waitFor(() => expect(onChanged).toHaveBeenCalledTimes(1));
    const patch = fetchMock.mock.calls.find(([, i]) => i?.method === "PATCH");
    expect(JSON.parse(String(patch?.[1]?.body))).toEqual({
      disabledFactors: ["ageing", "track-spikes"],
    });
    expect(await screen.findByText("off: Ageing, Track spikes")).toBeTruthy();
  });
});
