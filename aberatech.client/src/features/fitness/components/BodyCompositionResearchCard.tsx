import Accordion from "@mui/material/Accordion";
import AccordionDetails from "@mui/material/AccordionDetails";
import AccordionSummary from "@mui/material/AccordionSummary";
import Box from "@mui/material/Box";
import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
import Link from "@mui/material/Link";
import Table from "@mui/material/Table";
import TableBody from "@mui/material/TableBody";
import TableCell from "@mui/material/TableCell";
import TableHead from "@mui/material/TableHead";
import TableRow from "@mui/material/TableRow";
import Typography from "../../../components/Words";
import type { BodyReport, CalorieBudget } from "../core/api";
import { formatKg } from "../core/format";
import { useInPart } from "./Part";

/** The same research in Notion. */
export const NOTION_PAGE =
  "https://app.notion.com/p/4363731a4cfa813fb09ac0439c2038c8";

const DXA_NOTE = "https://app.notion.com/p/4343731a4cfa8184be65f12faa8d2b50";

/**
 * Male athletes as each paper measured them, in cm and kg. Whole kilograms
 * mark a value converted from pounds, where the paper was not read in kg.
 */
export interface AthleteRow {
  group: string;
  n: string;
  method: string;
  heightCm: number | null;
  weightKg: number | null;
  weightText?: string;
  bodyFat: string;
  fatKg: number | null;
  leanKg: number | null;
  leanText?: string;
  ffmi: number | null;
  source: { label: string; url: string };
}

export const ATHLETES: AthleteRow[] = [
  {
    group: "NCAA Division I distance runners",
    n: "42",
    method: "DXA",
    heightCm: 178.2,
    weightKg: 65.7,
    bodyFat: "11.4%",
    fatKg: 7.5,
    leanKg: 58.8,
    ffmi: 18.5,
    source: {
      label: "Carbuhn 2022",
      url: "https://pmc.ncbi.nlm.nih.gov/articles/PMC8844446/",
    },
  },
  {
    group: "Division I cross-country, over 100 km a week",
    n: "27",
    method: "DXA",
    heightCm: 176.4,
    weightKg: 64.8,
    bodyFat: "15.4%",
    fatKg: 10,
    leanKg: 54.8,
    ffmi: 17.6,
    source: {
      label: "McCormack 2019",
      url: "https://pmc.ncbi.nlm.nih.gov/articles/PMC10496742/",
    },
  },
  {
    group: "Kenyan All-Americans, 10K 28:07 to 28:24",
    n: "6",
    method: "skinfold",
    heightCm: 177,
    weightKg: 63,
    bodyFat: "5.3%",
    fatKg: 3,
    leanKg: 60,
    ffmi: 19.1,
    source: {
      label: "Kong 2008",
      url: "https://pmc.ncbi.nlm.nih.gov/articles/PMC3761913/",
    },
  },
  {
    group: "Elite Kenyan world and Olympic champions",
    n: "9",
    method: "scale (BIA)",
    heightCm: 174,
    weightKg: 56,
    bodyFat: "7.1%",
    fatKg: 4,
    leanKg: 52,
    ffmi: 17.2,
    source: { label: "Fudge 2006", url: "https://doi.org/10.1079/BJN20051608" },
  },
  {
    group: "Elite Ethiopian marathoners, 2:12 to 2:16",
    n: "8",
    method: "tape and scale",
    heightCm: 173.8,
    weightKg: 57.6,
    bodyFat: "not measured",
    fatKg: null,
    leanKg: null,
    ffmi: null,
    source: {
      label: "Beis 2011",
      url: "https://pmc.ncbi.nlm.nih.gov/articles/PMC3117768/",
    },
  },
  {
    group: "Air Force special warfare trainees",
    n: "1,036",
    method: "scale (BIA)",
    heightCm: 177.3,
    weightKg: 78.8,
    bodyFat: "11.8%",
    fatKg: 9.3,
    leanKg: 69.5,
    ffmi: 22.1,
    source: {
      label: "Feeney 2023",
      url: "https://pmc.ncbi.nlm.nih.gov/articles/PMC10449318/",
    },
  },
  {
    group: "CrossFit, 4 years' experience",
    n: "11",
    method: "DXA",
    heightCm: 176.1,
    weightKg: 83.3,
    bodyFat: "17.5%",
    fatKg: 14.6,
    leanKg: 68.7,
    ffmi: 22.2,
    source: {
      label: "Carreker 2020",
      url: "https://doi.org/10.3390/sports8070092",
    },
  },
  {
    group: "College wrestlers, at weight certification",
    n: "35",
    method: "DXA",
    heightCm: null,
    weightKg: null,
    weightText: "not reported",
    bodyFat: "14.3%",
    fatKg: null,
    leanKg: null,
    leanText: "64 (lean, DXA)",
    ffmi: null,
    source: {
      label: "Mann 2024",
      url: "https://digitalcommons.wku.edu/ijesab/vol16/iss3/83",
    },
  },
  {
    group: "Brazilian jiu-jitsu (BJJ), high level",
    n: "about 40 groups",
    method: "mostly skinfold",
    heightCm: null,
    weightKg: null,
    weightText: "68 to 84",
    bodyFat: "about 12% (5.3 to 19.9%)",
    fatKg: null,
    leanKg: null,
    ffmi: null,
    source: {
      label: "Andreato 2017",
      url: "https://pmc.ncbi.nlm.nih.gov/articles/PMC5306420/",
    },
  },
];

export interface YouRow {
  label: string;
  method: string;
  weightKg: number;
  bodyFat: number;
  fatKg: number;
  leanKg: number;
  /** Null until a height is on the profile. */
  ffmi: number | null;
}

/** What the athlete's rows take from the profile. */
export interface YouProfile {
  heightCm?: number | null;
  goalWeightKg?: number | null;
}

const shortDate = (iso: string) =>
  new Date(`${iso}T12:00:00`).toLocaleDateString("en-US", {
    day: "numeric",
    month: "short",
    year: "numeric",
  });

/** A row worked from one weight and body fat, at the profile's height. */
function row(
  label: string,
  method: string,
  weightKg: number,
  bodyFat: number,
  heightCm: number | null,
): YouRow {
  const leanKg = weightKg * (1 - bodyFat / 100);
  return {
    label,
    method,
    weightKg,
    bodyFat,
    fatKg: weightKg - leanKg,
    leanKg,
    ffmi: heightCm ? leanKg / (heightCm / 100) ** 2 : null,
  };
}

/** The method cell for the newest reading, from its tag. */
function readingMethod(body: BodyReport | undefined): string {
  const tag = body?.latestBodyFatTag;
  if (!tag) return "your reading";
  if (tag.kind === "scale-corrected" && tag.offsetPoints !== null) {
    const sign = tag.offsetPoints >= 0 ? "+" : "";
    return `scale${tag.rawPercent !== null ? ` ${tag.rawPercent.toFixed(1)}%` : ""}, ${sign}${tag.offsetPoints.toFixed(2)} to DXA`;
  }
  if (tag.kind === "scale") return "scale, not corrected";
  return "logged";
}

/**
 * The athlete's rows, worked from the signed-in profile. The newest DXA scan
 * is the source of truth and comes first. The newest scale reading, corrected
 * to that scan, follows as the daily estimate. The last row holds the first
 * row's lean mass at the profile's goal weight. A profile with no body fat
 * reading has no row: no number stands in for one.
 *
 * Until 2026-12-31 the height, the goal weight, and a stand-in body fat were
 * constants here, one athlete's, served to every visitor in the bundle.
 */
export function youRows(
  body: BodyReport | undefined,
  { heightCm = null, goalWeightKg = null }: YouProfile = {},
): YouRow[] {
  const latest = body?.points[body.points.length - 1];
  const weightKg = latest?.weightKg ?? null;
  const measured = body?.latestBodyFatPercent ?? null;
  const dxa = body?.latestDxa ?? null;
  const rows: YouRow[] = [];
  const scanWeightKg = dxa?.weightKg ?? weightKg;
  if (dxa && scanWeightKg !== null) {
    rows.push(
      row(
        `You, DXA ${shortDate(dxa.date)}`,
        "DXA",
        scanWeightKg,
        dxa.bodyFatPercent,
        heightCm,
      ),
    );
  }
  if (latest && measured !== null) {
    rows.push(
      row(
        `You now, ${shortDate(latest.date)}`,
        readingMethod(body),
        latest.weightKg,
        measured,
        heightCm,
      ),
    );
  }
  const first = rows[0];
  if (first && goalWeightKg && goalWeightKg > first.leanKg) {
    rows.push({
      label: `You at ${formatKg(goalWeightKg)}, ${first.method === "DXA" ? "DXA " : ""}lean mass held`,
      method: "arithmetic",
      weightKg: goalWeightKg,
      bodyFat: (1 - first.leanKg / goalWeightKg) * 100,
      fatKg: goalWeightKg - first.leanKg,
      leanKg: first.leanKg,
      ffmi: first.ffmi,
    });
  }
  return rows;
}

interface Topic {
  title: string;
  points: string[];
}

/** Stand-ins in TOPICS for the lines worked from the athlete's own numbers. */
const RATE = "{rate}";
const PROTEIN = "{protein}";
const ENERGY_AVAILABILITY = "{energy-availability}";
const MASS = "{mass}";

/** Exercise energy assumed for the estimate, kcal a day. */
const EXERCISE_KCAL = 500;

/**
 * The protein and energy availability lines, worked from the newest lean
 * mass and the newest calorie budget read from Lose It.
 */
export function leanMassPoints(
  leanKg: number | null | undefined,
  budget: CalorieBudget | null | undefined,
): {
  protein: string;
  energyAvailability: string;
} {
  if (!leanKg) {
    return {
      protein:
        "Your protein range is not worked: no body fat reading is logged.",
      energyAvailability:
        "Energy availability is not worked: no body fat reading is logged.",
    };
  }
  const kg = leanKg.toFixed(1);
  const low = Math.round(2.3 * leanKg);
  const high = Math.round(3.1 * leanKg);
  const protein = `Protein at 2.3 to 3.1 g per kg of lean mass is ${low} to ${high} g a day at your ${kg} kg of lean mass.`;
  if (!budget) {
    return {
      protein,
      energyAvailability:
        "Energy availability is not worked: no calorie budget has been read from Lose It.",
    };
  }
  const eaValue = (budget.kcal - EXERCISE_KCAL) / leanKg;
  const ea = eaValue.toFixed(1);
  const band =
    eaValue < 9
      ? "below the 9 to 25 band where the IOC says harm appears to start in men"
      : eaValue <= 25
        ? "inside the 9 to 25 band where the IOC says harm can start"
        : "above the 9 to 25 band where the IOC says harm can start";
  return {
    protein,
    energyAvailability: `Energy availability, estimated: (${budget.kcal.toLocaleString("en-US")} kcal, the Lose It budget for ${shortDate(budget.on)}, minus an assumed ${EXERCISE_KCAL} kcal of exercise) ÷ ${kg} kg = ${ea} kcal/kg a day, ${band}. Falling lifts, low libido, or testosterone in the lowest quarter of the range each point to eating more or slowing the rate.`,
  };
}

const mass = (kg: number) => kg.toFixed(1);

/** The weekly loss of the stated weight plan against Helms' range. */
export function rateLine(
  weightKg: number | null | undefined,
  kgPerWeek: number | null | undefined,
): string {
  if (!kgPerWeek) {
    return "No weight plan is set on the Weight plan card, so the rate is not checked.";
  }
  if (!weightKg) return "No weigh-in is logged, so the rate is not checked.";
  const pct = (kgPerWeek / weightKg) * 100;
  const verdict =
    pct > 1
      ? "above Helms' 0.5 to 1%"
      : pct < 0.5
        ? "below Helms' 0.5 to 1%"
        : "inside Helms' range";
  return `Your weight plan of ${kgPerWeek.toFixed(2)} kg a week is ${pct.toFixed(2)}% of your ${formatKg(weightKg)}, ${verdict}. Garthe's slow arm, which gained lean mass, would be ${(weightKg * 0.007).toFixed(2)} kg a week.`;
}

/** Race time gained per 1% of running economy (Hoogkamer et al. 2016). */
const TIME_PER_ECONOMY = 0.7;

/**
 * What the loss from the newest weight to the profile's goal weight is worth
 * in race time, or the ratio alone when either is missing.
 */
export function massLine(
  weightKg: number | null | undefined,
  goalWeightKg: number | null | undefined,
): string {
  if (!weightKg || !goalWeightKg || goalWeightKg >= weightKg) {
    return `Each 1% of mass lost as fat is worth about ${TIME_PER_ECONOMY}% of race time at the same fitness, at Hoogkamer's ${TIME_PER_ECONOMY} ratio. This is arithmetic, not a measured result.`;
  }
  const pct = ((weightKg - goalWeightKg) / weightKg) * 100;
  return `${Number(weightKg.toFixed(1))} to ${formatKg(goalWeightKg)}, all fat, is ${pct.toFixed(1)}% less mass. At Hoogkamer's ${TIME_PER_ECONOMY} ratio that is worth about ${(TIME_PER_ECONOMY * pct).toFixed(1)}% of race time at the same fitness. This is arithmetic, not a measured result.`;
}

/** The FFMI range of the runner rows in ATHLETES. */
const RUNNER_FFMI = [17.2, 19.1] as const;

/**
 * Why runners are light, with the runners' lean mass at the athlete's height
 * beside the athlete's own when both are known.
 */
export function runnersLine(
  leanKg: number | null | undefined,
  heightCm: number | null | undefined,
): string {
  const open =
    "Runners are light because they carry little lean mass, not only little fat.";
  const close = "Matching their body fat takes no lean mass off.";
  if (!leanKg || !heightCm) return `${open} ${close}`;
  const squared = (heightCm / 100) ** 2;
  const [low, high] = RUNNER_FFMI.map((ffmi) => mass(ffmi * squared));
  return `${open} At your height their FFMI of ${RUNNER_FFMI[0]} to ${RUNNER_FFMI[1]} is ${low} to ${high} kg of lean mass, and you carry ${mass(leanKg)} kg. ${close}`;
}

/** What the topics' worked lines read from the profile. */
export interface TopicInputs {
  /** Lean mass from the newest DXA scan, or the newest reading without one. */
  leanKg?: number | null;
  /** The newest weigh-in. */
  weightKg?: number | null;
  /** The stated weight plan's loss in kilograms a week. */
  kgPerWeek?: number | null;
  goalWeightKg?: number | null;
  budget?: CalorieBudget | null;
}

/** TOPICS with the lines worked from the athlete's profile. */
export function topicsFor({
  leanKg,
  weightKg,
  kgPerWeek,
  goalWeightKg,
  budget,
}: TopicInputs): Topic[] {
  const lines = leanMassPoints(leanKg, budget);
  const worked: Record<string, string> = {
    [PROTEIN]: lines.protein,
    [ENERGY_AVAILABILITY]: lines.energyAvailability,
    [RATE]: rateLine(weightKg, kgPerWeek),
    [MASS]: massLine(weightKg, goalWeightKg),
  };
  return TOPICS.map((topic) => ({
    ...topic,
    points: topic.points.map((point) => worked[point] ?? point),
  }));
}

export const TOPICS: Topic[] = [
  {
    title: "Why weight and fat matter for running",
    points: [
      "Carrying mass costs energy in rough proportion to the mass. Supporting body weight is up to 74% of the net cost of running (Teunissen, Grabowski, and Kram 2007, 10 recreational runners).",
      "1% of running economy is worth about 0.7% of race time. Each 100 g added per shoe raised metabolic cost 1.11% and slowed the 3000 m by 0.78% (Hoogkamer et al. 2016, 18 men under 20 min for 5 km).",
      "VO2max per kg rises with the mass lost when absolute VO2max holds. Losing fat holds it. Losing lean mass may not. This is arithmetic, not a measured result.",
      "Within Division I cross-country men, body fat did not correlate with race time (McCormack et al. 2019). At that level the spread is small.",
      MASS,
    ],
  },
  {
    title: "How low is too low",
    points: [
      "The IOC 2023 consensus on relative energy deficiency in sport (REDs) sets no body fat cutoff. It works from energy availability: food energy minus exercise energy, per kg of lean mass. In men, harm appears to start at about 9 to 25 kcal/kg a day (Mountjoy et al. 2023).",
      "Its male warning signs: testosterone below the reference range or in its lowest quarter, low libido, erectile dysfunction, and sperm changes.",
      "Ranger School men on a 1,200 kcal a day deficit for 8 weeks reached minimal body fat. Testosterone fell to 4.5 nmol/L and recovered quickly on refeeding (Friedl et al. 2000, n = 49, abstract read).",
      "A drug-free bodybuilder went from 14.8% to 4.5% body fat. Testosterone fell from 9.22 to 2.27 ng/mL. Strength had not fully recovered 6 months later (Rossow et al. 2013, n = 1).",
      "The often-quoted 3 to 5% essential fat for men has no primary source found.",
    ],
  },
  {
    title: "How fast to lose, and protein",
    points: [
      "Elite athletes losing 0.7% of body weight a week gained 2.1% lean mass. Those aiming for 1.4% achieved 1.0% a week and held lean mass flat. Both lifted 4 times a week (Garthe et al. 2011, n = 24, DXA).",
      "Lose 0.5 to 1% of body weight a week, slower as you get leaner. Eat 2.3 to 3.1 g of protein per kg of lean mass (Helms, Aragon, and Fitschen 2014).",
      RATE,
      PROTEIN,
      ENERGY_AVAILABILITY,
    ],
  },
  {
    title: "How to read a measurement",
    points: [
      "One DXA scan can be off by several points. In elite male judo athletes at 8 to 9% fat, DXA read 2.9 to 3.7 points high against a four-compartment reference. For change over time the limits were −3.7 to +5.3 points, so a 2 to 3 point change can be noise (Santos et al. 2010, n = 27).",
      "Scan fasted, rested, and the same way each time (Nana et al. 2012, abstract read).",
      "Scale bioimpedance read a median 2.2 points below DXA in lean young male footballers, worst at 8 to 12% fat (Leão et al. 2017, n = 38).",
    ],
  },
  {
    title: "Not verified",
    points: [
      "Friedl 2000, Teunissen 2007, Garthe 2011, and Nana 2012: abstract only.",
      "Mann 2024 is a conference abstract.",
      "Fudge 2006 does not state sex. Its events and masses fit men.",
      "Andreato 2017 is a review of about 40 groups, most measured by skinfold.",
      "Not found: sex-split DXA data for heavyweight rowers, Special Forces selection candidates, or US professional marathoners.",
    ],
  },
];

export default function BodyCompositionResearchCard({
  body,
  kgPerWeek,
  heightCm = null,
  goalWeightKg = null,
  budget = null,
}: {
  body?: BodyReport;
  /** The stated weight plan's loss in kilograms a week. */
  kgPerWeek?: number | null;
  /** The profile's height in centimeters. */
  heightCm?: number | null;
  /** The profile's goal weight. */
  goalWeightKg?: number | null;
  /** The newest calorie budget read from Lose It. */
  budget?: CalorieBudget | null;
}) {
  const inPart = useInPart();
  const you = youRows(body, { heightCm, goalWeightKg });
  // Lean mass from the newest DXA when there is one. The rate and the mass
  // line use the newest weigh-in.
  const leanKg = you[0]?.leanKg ?? null;
  const weightKg = body?.points[body.points.length - 1]?.weightKg ?? null;
  const topics = topicsFor({
    leanKg,
    weightKg,
    kgPerWeek,
    goalWeightKg,
    budget,
  });
  const rows =
    you.length === 0
      ? "No body fat reading is logged, so the table holds the athletes alone."
      : you[0].method === "DXA"
        ? "Your newest DXA scan is the source of truth and comes first. The row under it is your newest scale reading, corrected by the gap between the scale and DXA on the scan morning."
        : "Your row is your newest body fat reading.";
  const height = heightCm
    ? `Height is ${heightCm} cm.`
    : "Your height is not set. Set it on the Data tab, under Athlete profile, to see your FFMI.";
  return (
    <Card
      variant="outlined"
      component="section"
      sx={{ minWidth: 0, maxWidth: "100%" }}
      aria-label={inPart ? undefined : "Body composition research"}
    >
      <CardContent>
        {!inPart && (
          <Typography variant="h6">
            Body composition: you against male athletes
          </Typography>
        )}
        <Typography variant="body2" sx={{ color: "text.secondary", mb: 1 }}>
          Research of 14 Dec 2026. Male data only. Every athlete number was read
          in the paper&apos;s text, table, or abstract. {rows} {height}
        </Typography>
        <Typography variant="body2" sx={{ mb: 2 }}>
          <Link href={NOTION_PAGE} target="_blank" rel="noopener noreferrer">
            Open the full research in Notion
          </Link>
          .
        </Typography>
        {/* contain: inline-size keeps the table's width from widening the page on a phone. */}
        <Box
          sx={{
            overflowX: "auto",
            width: "100%",
            contain: "inline-size",
            mb: 2,
          }}
        >
          <Table size="small" aria-label="You against male athletes">
            <TableHead>
              <TableRow>
                <TableCell>Group</TableCell>
                <TableCell>n</TableCell>
                <TableCell>Method</TableCell>
                <TableCell align="right">Height (cm)</TableCell>
                <TableCell align="right">Weight (kg)</TableCell>
                <TableCell align="right">Body fat</TableCell>
                <TableCell align="right">Fat (kg)</TableCell>
                <TableCell align="right">Lean mass (kg)</TableCell>
                <TableCell align="right">FFMI (kg/m²)</TableCell>
                <TableCell>Source</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {you.map((r) => (
                <TableRow key={r.label} selected>
                  <TableCell>
                    <strong>{r.label}</strong>
                  </TableCell>
                  <TableCell>1</TableCell>
                  <TableCell>{r.method}</TableCell>
                  <TableCell align="right">{heightCm ?? "not set"}</TableCell>
                  <TableCell align="right">{mass(r.weightKg)}</TableCell>
                  <TableCell align="right">{r.bodyFat.toFixed(1)}%</TableCell>
                  <TableCell align="right">{mass(r.fatKg)}</TableCell>
                  <TableCell align="right">{mass(r.leanKg)}</TableCell>
                  <TableCell align="right">
                    {r.ffmi?.toFixed(1) ?? ""}
                  </TableCell>
                  <TableCell>
                    {r.method === "arithmetic"
                      ? "arithmetic"
                      : r.method === "DXA"
                        ? "your scan"
                        : "your own"}
                  </TableCell>
                </TableRow>
              ))}
              {ATHLETES.map((r) => (
                <TableRow key={r.group}>
                  <TableCell>{r.group}</TableCell>
                  <TableCell>{r.n}</TableCell>
                  <TableCell>{r.method}</TableCell>
                  <TableCell align="right">
                    {r.heightCm ?? "not reported"}
                  </TableCell>
                  <TableCell align="right">
                    {r.weightKg ?? r.weightText}
                  </TableCell>
                  <TableCell align="right">{r.bodyFat}</TableCell>
                  <TableCell align="right">{r.fatKg ?? ""}</TableCell>
                  <TableCell align="right">
                    {r.leanKg ?? r.leanText ?? ""}
                  </TableCell>
                  <TableCell align="right">{r.ffmi ?? ""}</TableCell>
                  <TableCell>
                    <Link
                      href={r.source.url}
                      target="_blank"
                      rel="noopener noreferrer"
                    >
                      {r.source.label}
                    </Link>
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </Box>
        <Typography variant="subtitle2" component="h3">
          What the table says
        </Typography>
        <Typography component="ul" variant="body2" sx={{ pl: 2.5, mt: 0.5 }}>
          <li>
            FFMI is lean mass in kg divided by height in meters squared. It
            compares lean mass across heights. Runners sit at 17.2 to 19.1.
            Special warfare trainees and CrossFit athletes sit at 22.1 to 22.2.
          </li>
          <li>{runnersLine(leanKg, heightCm)}</li>
          <li>
            Division I runners measured 11 to 15% body fat by DXA. A DXA scan
            settles where you are (
            <Link href={DXA_NOTE} target="_blank" rel="noopener noreferrer">
              DXA note
            </Link>
            ).
          </li>
          <li>
            Skinfold and scale readings sit 2 or more points below DXA in lean
            men. Compare DXA rows with DXA rows.
          </li>
        </Typography>
        {topics.map((topic) => (
          <Accordion key={topic.title} disableGutters variant="outlined">
            <AccordionSummary
              expandIcon={<span aria-hidden="true">▾</span>}
              aria-controls={`${slug(topic.title)}-content`}
              id={`${slug(topic.title)}-header`}
            >
              <Typography variant="subtitle2" component="h3">
                {topic.title}
              </Typography>
            </AccordionSummary>
            <AccordionDetails>
              <Typography component="ul" variant="body2" sx={{ pl: 2.5, m: 0 }}>
                {topic.points.map((point) => (
                  <li key={point}>{point}</li>
                ))}
              </Typography>
            </AccordionDetails>
          </Accordion>
        ))}
      </CardContent>
    </Card>
  );
}

function slug(text: string): string {
  return `bodycomp-${text.toLowerCase().replace(/[^a-z0-9]+/g, "-")}`;
}
