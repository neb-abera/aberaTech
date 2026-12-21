// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import RoutesCard, {
  CERTIFICATES,
  CERTIFIED,
  START_AREAS,
  TRAILS,
} from "../RoutesCard";

afterEach(cleanup);

const hrefs = () =>
  screen.getAllByRole("link").map((a) => a.getAttribute("href"));

describe("RoutesCard", () => {
  it("links every course to Garmin Connect and both guides", () => {
    render(<RoutesCard />);
    const links = hrefs();
    for (const route of [...CERTIFIED, ...TRAILS])
      expect(links).toContain(
        `https://connect.garmin.com/app/course/${route.courseId}`,
      );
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

  it("groups the five Hains Point courses under one start", () => {
    render(<RoutesCard />);
    expect(START_AREAS[0].courses).toHaveLength(5);
    for (const c of START_AREAS[0].courses)
      expect(c.name.startsWith("Hains Pt")).toBe(true);
    expect(
      screen.getByRole("heading", { name: "Hains Point, East Potomac Park" }),
    ).toBeTruthy();
  });

  it("leads each start with its drive from home", () => {
    render(<RoutesCard />);
    expect(screen.getByText("7.6 km, 14 min drive")).toBeTruthy();
    expect(
      screen.getByText(/7\.8 km route · 114\.7 km, 80 min drive/),
    ).toBeTruthy();
  });

  it("gives no drive in miles", () => {
    render(<RoutesCard />);
    expect(screen.queryByText(/\d mi, \d+ min drive/)).toBeNull();
    expect(screen.queryByText(/mi and \d+ min from home/)).toBeNull();
  });

  it("lists start areas and trails nearest first", () => {
    const areas = START_AREAS.map((a) => a.drive.km);
    const trails = TRAILS.map((t) => t.drive.km);
    expect(areas).toEqual([...areas].sort((a, b) => a - b));
    expect(trails).toEqual([...trails].sort((a, b) => a - b));
  });

  // Every field of the approved DC time trial courses guide ships on the card:
  // the certificate and map, certified-through year, where each mark sits,
  // surface, and drawbacks. On 21 Dec 2026 the card shipped without them.
  it("carries every approved guide field for each certified course", () => {
    render(<RoutesCard />);
    const links = hrefs();
    for (const c of CERTIFIED) {
      const cert = CERTIFICATES[c.certificate];
      expect(cert, c.certificate).toBeTruthy();
      expect(cert.url).toMatch(
        /^https:\/\/certifiedroadraces\.com\/certificate\/generate-view\.php\//,
      );
      expect(links).toContain(cert.url);
      expect(cert.until).toBeGreaterThanOrEqual(2027);
      for (const field of [cert.marks, cert.surface, cert.drawbacks])
        expect(field.length).toBeGreaterThan(10);
      expect(screen.getAllByText(cert.marks).length).toBeGreaterThan(0);
    }
    expect(
      screen.getAllByText(/Certificate and map \(PDF\), certified through/),
    ).toHaveLength(CERTIFIED.length);
  });
});
