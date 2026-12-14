/**
 * Boys' times in Maryland class 4A, the largest public schools in the state,
 * spring 2026, and one Division I program's walk-on standard beside them.
 * The region levels are read from the official results the MPSSAA links from
 * its region results page. Each is the median of the four regions, so one
 * fast or slow region does not set it. The state champion is the winner of
 * the 4A final at the MPSSAA state meet.
 */

export const REGION_RESULTS_URL =
  "https://www.mpssaa.org/2026/track-and-field/region-track-and-field-meet-results/";

export const REGION_MEETS: readonly { name: string; url: string }[] = [
  {
    name: "West",
    url: "https://www.athletic.net/TrackAndField/meet/637510/results",
  },
  {
    name: "North",
    url: "https://www.athletic.net/TrackAndField/meet/641892/results",
  },
  {
    name: "South",
    url: "https://www.athletic.net/TrackAndField/meet/650243/results",
  },
  {
    name: "East",
    url: "https://www.athletic.net/TrackAndField/meet/650461/results",
  },
];

/** The official results of the 2026 MPSSAA state meet, every class. */
export const STATE_MEET_URL =
  "https://www.athletic.net/TrackAndField/meet/650219/results";

/** Villanova's published walk-on and scholarship standards, October 2024. */
export const D1_STANDARDS_URL =
  "https://villanova.com/sports/2024/10/11/track-field-walk-on-scholarship-standards.aspx";

export interface Level {
  key: "field" | "scorer" | "qualifier" | "champion" | "d1";
  name: string;
  meaning: string;
}

export const LEVELS: readonly Level[] = [
  {
    key: "field",
    name: "Region runner",
    meaning:
      "the middle runner of every boy who ran the event at the four region meets",
  },
  {
    key: "scorer",
    name: "Region scorer",
    meaning: "8th place, the last to score points",
  },
  {
    key: "qualifier",
    name: "State qualifier",
    meaning: "the MPSSAA 4A standard that sends a runner to the state meet",
  },
  {
    key: "champion",
    name: "State champion",
    meaning: "the winner of the 4A final at the MPSSAA state meet, May 2026",
  },
  {
    key: "d1",
    name: "D1 walk-on",
    meaning:
      "the slowest mark Villanova's coaches consider for a place on the team. Each Division I program sets its own, and Villanova is a top distance program",
  },
];

export interface EventBenchmark {
  event: string;
  meters: number;
  /** Boys who finished the event across the four regions. */
  runners: number;
  seconds: Record<Level["key"], number>;
}

export const BENCHMARKS: readonly EventBenchmark[] = [
  {
    event: "100 m",
    meters: 100,
    runners: 117,
    seconds: {
      field: 11.57,
      scorer: 11.29,
      qualifier: 10.87,
      champion: 10.55,
      d1: 10.7,
    },
  },
  {
    event: "200 m",
    meters: 200,
    runners: 116,
    seconds: {
      field: 23.54,
      scorer: 22.79,
      qualifier: 21.78,
      champion: 21.28,
      d1: 21.8,
    },
  },
  {
    event: "400 m",
    meters: 400,
    runners: 110,
    seconds: {
      field: 53.14,
      scorer: 51.42,
      qualifier: 48.89,
      champion: 47.5,
      d1: 48.7,
    },
  },
  {
    event: "800 m",
    meters: 800,
    runners: 109,
    seconds: {
      field: 126.9,
      scorer: 123.43,
      qualifier: 116.89,
      champion: 112.74,
      d1: 113,
    },
  },
  {
    event: "1600 m",
    meters: 1600,
    runners: 106,
    seconds: {
      field: 288.82,
      scorer: 276.08,
      qualifier: 263.29,
      champion: 255.04,
      d1: 252,
    },
  },
  {
    event: "3200 m",
    meters: 3200,
    runners: 72,
    seconds: {
      field: 631.89,
      scorer: 626.27,
      qualifier: 578.1,
      champion: 552.21,
      d1: 545,
    },
  },
];

/** A race time as it is read off a results sheet: 10.88, 48.96, 4:22.14. */
export function formatMark(seconds: number): string {
  if (seconds < 60) return seconds.toFixed(2);
  const m = Math.floor(seconds / 60);
  const s = seconds - m * 60;
  return `${m}:${s.toFixed(2).padStart(5, "0")}`;
}

/** The pace a time over a distance holds, in seconds per km and per mile. */
export function paceOf(
  seconds: number,
  meters: number,
): { perKm: number; perMile: number } {
  return {
    perKm: (seconds / meters) * 1000,
    perMile: (seconds / meters) * 1609.344,
  };
}

export interface RoadRace {
  event: string;
  meters: number;
  race: string;
  /** Men who finished, as the race's own results list them. */
  men: number;
  source: { name: string; url: string };
  /** Finish time of the man at each share of the field, from the front. */
  seconds: Record<RoadShare, number>;
}

export type RoadShare = "top1" | "top5" | "top10" | "top25" | "half";

export const ROAD_SHARES: readonly { key: RoadShare; name: string }[] = [
  { key: "top1", name: "Top 1%" },
  { key: "top5", name: "Top 5%" },
  { key: "top10", name: "Top 10%" },
  { key: "top25", name: "Top 25%" },
  { key: "half", name: "Half the field" },
];

export const ROAD_RACES: readonly RoadRace[] = [
  {
    event: "5 km",
    meters: 5000,
    race: "Big House 5K, Ann Arbor, MI, 2026",
    men: 4310,
    source: {
      name: "official results",
      url: "https://runsignup.com/Race/Results/5483#resultSetId-643770",
    },
    seconds: {
      top1: 1133,
      top5: 1282,
      top10: 1391,
      top25: 1626,
      half: 2034,
    },
  },
  {
    event: "10 km",
    meters: 10000,
    race: "Monument Avenue 10K, Richmond, VA, 2025",
    men: 7641,
    source: {
      name: "official results",
      url: "https://runsignup.com/Race/Results/53948#resultSetId-543730",
    },
    seconds: {
      top1: 2206,
      top5: 2582,
      top10: 2790,
      top25: 3197,
      half: 3761,
    },
  },
  {
    event: "10 mile",
    meters: 16093.44,
    race: "Cherry Blossom Ten Mile, Washington, DC, 2026",
    men: 8765,
    source: {
      name: "2026 yearbook, men's results",
      url: "https://cherryblossom.org/wp-content/uploads/2026/06/CB26_Yearbook_June16Update-Corrected.pdf",
    },
    seconds: {
      top1: 3198,
      top5: 3775,
      top10: 4086,
      top25: 4685,
      half: 5372,
    },
  },
  {
    event: "Half marathon",
    meters: 21097.5,
    race: "Indianapolis Mini-Marathon, 2026",
    men: 11012,
    source: {
      name: "official placings, men",
      url: "https://results2.xacte.com/#/e/2625/placings?cat=10300&sex=0",
    },
    seconds: {
      top1: 4612,
      top5: 5380,
      top10: 5875,
      top25: 6699,
      half: 7750,
    },
  },
  {
    event: "Marathon",
    meters: 42195,
    race: "Chicago Marathon, 2025",
    men: 29548,
    source: {
      name: "official results, men",
      url: "https://results.chicagomarathon.com/2025/?pid=list&event=MAR_9TGG96381A5&search[sex]=M",
    },
    seconds: {
      top1: 9229,
      top5: 10063,
      top10: 10613,
      top25: 12050,
      half: 14148,
    },
  },
];

/** The place in the order that a share of the field reaches: top 10% of 8,765 is 877th. */
export function placeFor(share: RoadShare, men: number): number {
  const percent = { top1: 1, top5: 5, top10: 10, top25: 25, half: 50 }[share];
  return Math.ceil((men * percent) / 100);
}

/** 431 gives "431st", 1102 gives "1,102nd", 2955 gives "2,955th". */
export function ordinal(n: number): string {
  const tens = n % 100;
  const ones = n % 10;
  const suffix =
    tens >= 11 && tens <= 13
      ? "th"
      : ones === 1
        ? "st"
        : ones === 2
          ? "nd"
          : ones === 3
            ? "rd"
            : "th";
  return `${n.toLocaleString("en-US")}${suffix}`;
}
