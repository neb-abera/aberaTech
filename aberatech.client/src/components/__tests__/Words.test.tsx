// @vitest-environment jsdom
import { cleanup, render } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import Words from "../Words";

afterEach(cleanup);

const held = (node: React.ReactNode) => {
  const { container } = render(<Words variant="body2">{node}</Words>);
  return {
    said: container.textContent,
    dates: [...container.querySelectorAll("span")].map((s) => s.textContent),
  };
};

describe("Words", () => {
  it("holds each date in a sentence together and leaves the words alone", () => {
    const text = "From 2030-01-31 to 2030-02-28, 12-15 reps.";
    expect(held(text)).toEqual({
      said: text,
      dates: ["2030-01-31", "2030-02-28"],
    });
  });

  it("holds a date that is a value of its own in the sentence", () => {
    const date = "2030-01-31";
    expect(held(<>Measured on {date}.</>).dates).toEqual([date]);
    const { container } = render(<Words>Measured on {date}.</Words>);
    expect(container.querySelector("span")?.textContent).toBe(date);
  });
});

const sources = import.meta.glob<string>("../../features/fitness/**/*.tsx", {
  query: "?raw",
  import: "default",
  eager: true,
});

describe("a fitness page", () => {
  it("writes its words with Words, so its dates stay whole", () => {
    const own = Object.entries(sources).filter(
      ([file]) => !file.includes("__tests__"),
    );
    expect(own.length).toBeGreaterThan(40);
    expect(
      own
        .filter(([, source]) => source.includes('"@mui/material/Typography"'))
        .map(([file]) => file),
    ).toEqual([]);
  });
});
