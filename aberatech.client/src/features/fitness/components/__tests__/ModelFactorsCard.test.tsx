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

  it("shows Natural beast mode's arithmetic and saves how much applies", async () => {
    const natural = {
      id: "natural-ability",
      name: "Natural beast mode",
      effect: "Your untrained level comes from your own result.",
      whenOff: "VDOT 38.",
      source: "HERITAGE (2001)",
      sourceUrl: null,
      on: true,
      share: 1,
      steps: [
        {
          label: "Every ceiling moves by",
          expression: "untrained level minus 38",
          value: "+6.1 VDOT",
          citationId: null,
        },
      ],
    };
    const fetchMock = vi.fn((_url: string, init?: RequestInit) => {
      if (init?.method === "PATCH")
        return Promise.resolve(new Response(null, { status: 204 }));
      return Promise.resolve(Response.json([natural]));
    });
    vi.stubGlobal("fetch", fetchMock);
    const onChanged = vi.fn();

    render(<ModelFactorsCard onChanged={onChanged} />);
    fireEvent.click(await screen.findByText("Model factors"));

    expect(await screen.findByText("+6.1 VDOT")).toBeTruthy();
    const slider = screen.getByRole("slider");
    expect(slider.getAttribute("aria-valuenow")).toBe("100");
    fireEvent.keyDown(slider, { key: "End" });
    fireEvent.keyDown(slider, { key: "Home" });

    // The slider moves at once, before anything is saved.
    expect(slider.getAttribute("aria-valuenow")).toBe("0");
    await waitFor(() => expect(onChanged).toHaveBeenCalled());
    const patches = fetchMock.mock.calls.filter(
      ([, i]) => i?.method === "PATCH",
    );
    expect(JSON.parse(String(patches[patches.length - 1]?.[1]?.body))).toEqual({
      naturalAbilityShare: 0,
    });
  });
});
