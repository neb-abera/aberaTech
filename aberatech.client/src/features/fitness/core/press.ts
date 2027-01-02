/**
 * A press on a button ends where it began. Fresh data that lands between the
 * press and the release can push the button out from under the finger, and the
 * browser then sends no click. On 2027-01-01 "Save incline" moved 110 px after
 * an import and the save was lost. The shared read (api.ts) and the plan's read
 * (runPlan.ts) wait here, so nothing they bring moves until the finger is up.
 */
const PRESSED = 'button, a, [role="button"], [role="tab"], summary';

/** A release the page never hears of (outside the window) holds a read no longer than this. */
export const LONGEST_PRESS_MS = 2_000;

let press: Promise<void> | null = null;

function begin(event: PointerEvent) {
  const target = event.target;
  if (!(target instanceof Element) || !target.closest(PRESSED)) return;
  press = new Promise((resolve) => {
    const end = () => {
      document.removeEventListener("pointerup", end, true);
      document.removeEventListener("pointercancel", end, true);
      clearTimeout(longest);
      // The click comes right after the release. It goes first.
      setTimeout(() => {
        press = null;
        resolve();
      }, 0);
    };
    const longest = setTimeout(end, LONGEST_PRESS_MS);
    document.addEventListener("pointerup", end, true);
    document.addEventListener("pointercancel", end, true);
  });
}

if (typeof document !== "undefined") {
  document.addEventListener("pointerdown", begin, true);
}

/** Resolves at once, or when the press in progress has ended. */
export async function afterPress(): Promise<void> {
  while (press) await press;
}
