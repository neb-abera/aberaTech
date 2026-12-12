/**
 * The self-study mathematics degree, at /math-degree. data/math-degree.json
 * follows the University of Maryland's Traditional track course list in
 * order. Each unit is one course: the book sections, the MIT OpenCourseWare
 * lectures and problem sets, and Math Academy where it teaches the course.
 * data/math-degree-link-check.json records how every address was opened.
 */
import raw from "../data/math-degree.json";
import type { Syllabus } from "./syllabus";

export const degreeSyllabus = raw as unknown as Syllabus;
