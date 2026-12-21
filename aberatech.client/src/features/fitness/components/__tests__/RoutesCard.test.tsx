// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import RoutesCard, { CERTIFIED, TRAILS } from "../RoutesCard";

afterEach(cleanup);

describe("RoutesCard", () => {
  it("links every course to Garmin Connect and both guides", () => {
    render(<RoutesCard />);
    for (const route of [...CERTIFIED, ...TRAILS]) {
      expect(
        screen.getByRole("link", { name: route.name }).getAttribute("href"),
      ).toBe(`https://connect.garmin.com/app/course/${route.courseId}`);
    }
    expect(screen.getByRole("link", { name: "Course guide" })).toBeTruthy();
    expect(screen.getByRole("link", { name: "Trail guide" })).toBeTruthy();
  });

  it("holds 10 certified and 7 trail courses, each listed once", () => {
    expect(CERTIFIED).toHaveLength(10);
    expect(TRAILS).toHaveLength(7);
    const ids = [...CERTIFIED, ...TRAILS].map((route) => route.courseId);
    expect(new Set(ids).size).toBe(17);
  });

  it("names every trail course Trail: and no time trial", () => {
    for (const route of TRAILS)
      expect(route.name.startsWith("Trail: ")).toBe(true);
    for (const route of CERTIFIED)
      expect(route.name.startsWith("Trail")).toBe(false);
  });

  it("states the certified distance beside Garmin's reading", () => {
    render(<RoutesCard />);
    expect(
      screen.getByText(/5 mi certified · Garmin reads 8\.02 km/),
    ).toBeTruthy();
  });
});
