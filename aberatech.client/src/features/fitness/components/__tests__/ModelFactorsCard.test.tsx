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

  it("explains trainability with his number first, then the study, each with its source", async () => {
    const trainability = {
      id: "trainability",
      name: "Genetic trainability",
      effect: "How much fitness a week buys you.",
      whenOff: "Near the average.",
      source: "HERITAGE (1999)",
      sourceUrl: null,
      on: false,
      about: [
        {
          text: "At 1.00 a week buys the average gain.",
          source: null,
          sourceUrl: null,
        },
        {
          text: "VO2max rose about 400 ml/min on average.",
          source: "Genomic predictors (2011)",
          sourceUrl: "https://example.org/heritage",
        },
      ],
      steps: [
        {
          label: "What your runs say",
          expression: "9 months of runs, middle 80%",
          value: "1.01 (0.76 to 1.26)",
          source: null,
          sourceUrl: null,
        },
      ],
      scale: [
        {
          label: "Average gain",
          expression: "about 400 ml/min of VO2max",
          value: "1.00",
          source: "Genomic predictors (2011)",
          sourceUrl: "https://example.org/heritage",
        },
      ],
    };
    vi.stubGlobal(
      "fetch",
      vi.fn(() => Promise.resolve(Response.json([trainability]))),
    );

    render(<ModelFactorsCard onChanged={() => {}} />);
    fireEvent.click(await screen.findByText("Model factors"));
    fireEvent.click(await screen.findByText("What it is, and your number"));

    expect(await screen.findByText("1.01 (0.76 to 1.26)")).toBeTruthy();
    expect(screen.getByText("× the average")).toBeTruthy();
    expect(screen.getByText(/rose about 400 ml\/min/)).toBeTruthy();
    const links = screen.getAllByRole("link", {
      name: "Genomic predictors (2011)",
    });
    expect(links.length).toBe(2);
    expect(links[0].getAttribute("href")).toBe("https://example.org/heritage");
  });
});
