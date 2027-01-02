/**
 * Finds the element whose whole text is this. `getByText` reads an element's
 * own text and skips its children's, and a date sits in a child (Words.tsx).
 */
export const reads = (said: string) => (_: string, element: Element | null) =>
  element?.textContent === said &&
  [...element.children].every((child) => child.textContent !== said);
