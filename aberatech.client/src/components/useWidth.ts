import * as React from "react";

/**
 * The element's width in pixels. A chart drawn to it keeps its words at the
 * size they are written in, on a phone and on a desktop.
 */
export default function useWidth(
  start = 640,
): [(node: Element | null) => void, number] {
  const [width, setWidth] = React.useState(start);
  const observer = React.useRef<ResizeObserver | null>(null);
  const ref = React.useCallback((node: Element | null) => {
    observer.current?.disconnect();
    if (!node || typeof ResizeObserver === "undefined") return;
    // A hidden element measures 0, and the chart keeps the width it had.
    const take = (now: number) => {
      if (now > 0) setWidth(now);
    };
    // Measured before the first paint, so the chart does not change size.
    take(node.getBoundingClientRect().width);
    observer.current = new ResizeObserver(([entry]) =>
      take(entry.contentRect.width),
    );
    observer.current.observe(node);
  }, []);
  return [ref, width];
}

/** A chart's height: less on a card under 480 px wide, such as a phone's. */
export const heightFor = (width: number, phone: number, desktop: number) =>
  width < 480 ? phone : desktop;
