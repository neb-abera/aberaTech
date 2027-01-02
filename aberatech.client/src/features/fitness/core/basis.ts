import type { AnchorInfo } from "./api";
import { formatSeconds } from "./format";

/** Where the paces' fitness came from: a test, a race, or a typed value. */
export interface Basis {
  words: string;
  link: string | null;
}

const KIND_WORDS: Record<AnchorInfo["kind"], string> = {
  Recording: "a recorded run",
  Entered: "a race entered on this page",
  Aft2Mile: "an Army Fitness Test (AFT) 2-mile",
  TypedVdot: "a VDOT typed into the profile",
  Default: "the profile's starting VDOT",
};

/**
 * A race's name without its detail: the part before the first comma or
 * bracket. A test logged by hand carries its course and its watch readings
 * in the name, and the Tests list shows those in full.
 */
export function shortName(name: string | null): string {
  return name?.split(/[,(]/)[0].trim() || "race";
}

export function longDate(iso: string): string {
  const [y, m, d] = iso.split("-").map(Number);
  return new Date(Date.UTC(y, m - 1, d)).toLocaleDateString("en-US", {
    weekday: "short",
    day: "numeric",
    month: "short",
    year: "numeric",
    timeZone: "UTC",
  });
}

/** The anchor in words: what it was, when, how far, how fast, and where. */
export function basisOf(anchor: AnchorInfo | null | undefined): Basis {
  if (!anchor || anchor.kind === "Default" || anchor.kind === "TypedVdot") {
    const when = anchor?.on ? `, dated ${longDate(anchor.on)}` : "";
    return {
      words: `${KIND_WORDS[anchor?.kind ?? "Default"]}${when}. No race or test is on file. Run a two-mile time trial and enter it to replace it`,
      link: null,
    };
  }
  const parts = [`${anchor.name ?? "Unnamed"}, ${KIND_WORDS[anchor.kind]}`];
  if (anchor.on) parts.push(`on ${longDate(anchor.on)}`);
  if (anchor.distanceMeters && anchor.seconds) {
    parts.push(
      `${(anchor.distanceMeters / 1000).toFixed(1)} km in ${formatSeconds(anchor.seconds)}`,
    );
  }
  if (anchor.altitudeMeters)
    parts.push(
      `at ${Math.round(anchor.altitudeMeters).toLocaleString("en-US")} m altitude`,
    );
  return { words: parts.join(", "), link: anchor.link ?? null };
}
