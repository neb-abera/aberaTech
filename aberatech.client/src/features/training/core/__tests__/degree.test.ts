import { describe, expect, it } from "vitest";
import linkCheck from "../../data/math-degree-link-check.json";
import { degreeSyllabus as degree } from "../degree";
import { readError, sameValue } from "../grade";
import { emptyTraining, type Solves, unitStates } from "../progress";

/**
 * The degree is data, so these tests hold it to its own rules: every id
 * unique, every course after the courses it requires, every address opened
 * and recorded, every question answerable by the page's grader.
 */

const links = linkCheck.links as Record<string, { status?: number }>;
const lessons = degree.units.flatMap((unit) => unit.lessons);
const items = lessons.flatMap((lesson) => lesson.items);
const questions = lessons.flatMap((lesson) => lesson.questions ?? []);
const none: Solves = { codeforces: null, atcoder: null };

describe("the math degree", () => {
  it("runs on its own page and progress document, with no judges", () => {
    expect(degree.base).toBe("/math-degree");
    expect(degree.documentKey).toBe("math-degree");
    expect(degree.judges).toBe(false);
  });

  it("has a unique id for every unit, lesson, item, and question", () => {
    const ids = [
      ...degree.units.map((unit) => unit.id),
      ...lessons.map((lesson) => lesson.id),
      ...items.map((item) => item.id),
      ...questions.map((question) => question.id),
    ];
    expect(new Set(ids).size).toBe(ids.length);
  });

  it("lists every course after the courses it requires", () => {
    const seen = new Set<string>();
    for (const unit of degree.units) {
      for (const id of unit.requires ?? []) {
        expect(seen.has(id), `${unit.id} requires ${id}`).toBe(true);
      }
      seen.add(unit.id);
    }
  });

  it("opens only the courses with nothing to wait on, at the start", () => {
    const states = unitStates(
      emptyTraining(degree),
      none,
      new Date("2027-01-04T12:00:00Z"),
      degree,
    );
    const open = degree.units
      .filter((unit) => states.get(unit.id)?.state === "open")
      .map((unit) => unit.id);
    expect(open).toEqual(["calculus", "oop"]);
  });

  it("names a known system and a positive time on every item", () => {
    const systems = new Set(degree.systems.map((system) => system.id));
    for (const item of items) {
      expect(systems.has(item.system), item.id).toBe(true);
      expect(item.minutes, item.id).toBeGreaterThan(0);
      expect(item.what.length, item.id).toBeGreaterThan(10);
    }
  });

  it("names a listed book on every item that reads one", () => {
    const books = new Set((degree.books ?? []).map((book) => book.id));
    for (const item of items.filter((item) => item.book)) {
      expect(books.has(item.book ?? ""), item.id).toBe(true);
    }
  });

  it("gives every book a free copy, a price, or the copy he owns", () => {
    for (const book of degree.books ?? []) {
      expect(!!(book.free || book.buy || book.owned), book.id).toBe(true);
      expect(book.evidence.length, book.id).toBeGreaterThan(0);
    }
  });

  it("links only addresses the link check opened and found", () => {
    const addresses = [
      ...items.flatMap((item) => [
        ...(item.url ? [item.url] : []),
        ...(item.links ?? []).map((link) => link.url),
      ]),
      ...questions.map((question) => question.ref.url),
      ...(degree.books ?? []).flatMap((book) => [
        ...(book.free ? [book.free] : []),
        ...(book.buy ? [book.buy.url] : []),
        ...book.evidence.map((link) => link.url),
      ]),
      ...degree.systems
        .map((system) => system.url)
        .filter((url) => url.startsWith("http")),
    ];
    expect(addresses.filter((url) => !(url in links))).toEqual([]);
    expect(addresses.filter((url) => links[url].status !== 200)).toEqual([]);
  });

  it("grades every number answer with the page's own grader", () => {
    for (const question of questions) {
      if (question.type !== "number") continue;
      expect(readError(question.answer), question.id).toBeNull();
      expect(sameValue(question.answer, question.answer), question.id).toBe(
        true,
      );
    }
  });

  it("points every pretest and mastery check at the unit's own questions", () => {
    for (const unit of degree.units) {
      const own = new Set(
        unit.lessons.flatMap((lesson) =>
          (lesson.questions ?? []).map((question) => question.id),
        ),
      );
      for (const id of [...(unit.pretest ?? []), ...(unit.mastery ?? [])]) {
        expect(own.has(id), `${unit.id}: ${id}`).toBe(true);
      }
    }
  });

  it("sets a full-time week of 30 hours in every phase", () => {
    for (const phase of degree.phases) {
      expect(phase.hoursPerWeek).toBe(30);
      expect(phase.week.reduce((sum, block) => sum + block.minutes, 0)).toBe(
        30 * 60,
      );
    }
  });
});
