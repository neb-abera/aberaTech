import * as React from "react";

/**
 * Keeps an element where it is on the screen while the page around it is
 * drawn again. Call the returned function when a press on the element changes
 * the page. The page then scrolls by as much as the element moved, until the
 * reader scrolls or presses again.
 *
 * On 2027-01-01 a tap on the Two at once field added a button to a card above
 * it, and the field moved 52 px under the finger.
 */
export default function useHoldStill(
  element: React.RefObject<HTMLElement | null>,
): () => void {
  const held = React.useRef<number | null>(null);

  // Every render, since any of them can move the element.
  React.useLayoutEffect(() => {
    if (held.current === null || !element.current) return;
    const moved = element.current.getBoundingClientRect().top - held.current;
    if (Math.abs(moved) >= 0.5)
      window.scrollBy({ top: moved, behavior: "instant" });
  });

  React.useEffect(() => {
    const release = () => {
      held.current = null;
    };
    const signs = ["wheel", "touchmove", "pointerdown", "keydown"] as const;
    for (const sign of signs)
      document.addEventListener(sign, release, {
        capture: true,
        passive: true,
      });
    return () => {
      for (const sign of signs)
        document.removeEventListener(sign, release, { capture: true });
    };
  }, []);

  return React.useCallback(() => {
    held.current = element.current?.getBoundingClientRect().top ?? null;
  }, [element]);
}
