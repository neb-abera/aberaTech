import { useCallback, useRef } from "react";

/**
 * Lets a component that reads the same thing twice keep the newest answer.
 *
 * Call the returned function when a read begins. It gives back a check that is
 * true until another read begins. Answers can arrive out of order, and an
 * older one must not replace a newer one.
 */
export function useNewestRead(): () => () => boolean {
  const newest = useRef(0);
  return useCallback(() => {
    newest.current += 1;
    const mine = newest.current;
    return () => mine === newest.current;
  }, []);
}
