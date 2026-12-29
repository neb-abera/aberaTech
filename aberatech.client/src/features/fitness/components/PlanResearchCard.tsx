import Accordion from "@mui/material/Accordion";
import AccordionDetails from "@mui/material/AccordionDetails";
import AccordionSummary from "@mui/material/AccordionSummary";
import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
import Link from "@mui/material/Link";
import Typography from "@mui/material/Typography";
import { useInPart } from "./Part";

interface Source {
  label: string;
  url: string;
}

interface Topic {
  title: string;
  /** How the notes were taken: read, heard, or reported by someone else. */
  how: string;
  points: string[];
  sources: Source[];
}

/** The same notes in Notion, with the book checklist. */
export const NOTION_PAGE =
  "https://app.notion.com/p/4363731a4cfa81bfa697c5c0ee48aa91";

const DANIELS_3RD = "https://books.google.com/books?id=ovN6DwAAQBAJ";
const DANIELS_4TH = "https://books.google.com/books?id=lSwOEAAAQBAJ";

/**
 * Research notes behind a 2-mile and 5K plan, kept for the owner to check
 * against the books. Static: each line names how it was taken.
 */
export const TOPICS: Topic[] = [
  {
    title: "First: build to 72 to 97 km a week",
    how: "Heard: Daniels in a V.O2 video, transcript read in full.",
    points: [
      "Daniels adds 1 mile (1.6 km) a week for each run in the week: 5 runs, add 8 km. The most is 16 km (10 miles), even on doubles.",
      "Hold each level at least 4 weeks before the next step. He calls the 10% a week rule one of the dumbest he has heard.",
      "Example from 32 km on 5 runs: 40 at week 4, 48 at week 8, 56 at week 12, 64 at week 16, and 72 at week 20. Six runs a week reaches 71 at week 16.",
    ],
    sources: [
      {
        label: "Jack Daniels, Increasing weekly mileage (V.O2, 17 Jul 2015)",
        url: "https://www.youtube.com/watch?v=wnEI8MPVOas",
      },
    ],
  },
  {
    title: "Daniels: 1,500 m to 2-mile plan",
    how: "Read: the publisher's Google Books preview, 3rd ed. ch. 10 (pp. 161 to 173) and 4th ed. ch. 12 (pp. 179 to 188). Not every page shows.",
    points: [
      "24 weeks in four phases of 6 weeks. Plans at 48, 72, and 97 km a week, which are 30, 45, and 60 miles in the book (4th ed. Table 12.1 is the 30-mile plan).",
      "Each week has three quality (Q) days. Q1 is the long (L) run, usually Sunday. Q2 and Q3 go Monday and Thursday or Tuesday and Friday, with two easy (E) days between them (4th ed. p. 181).",
      "The L run is 30% of the week at 64 km (40 miles) or less and 25% above that, never over 150 minutes (3rd ed. p. 243).",
      "Phase I: E running, strides (ST), and moderate (Mod) runs 12 to 19 seconds a km faster than E (20 to 30 seconds a mile). Non-Q days are E runs of at least 30 minutes (4th ed. pp. 181 to 182).",
      "Phase II: repetition (R) work at a conservative estimate of your current mile race pace, for example 10 × 200 m R with 200 m jogs (4th ed. p. 181, Table 12.1 week 7).",
      "Phase III, which Daniels calls the most demanding: interval (I) and threshold (T) work. R gets 1 second faster per 200 m. I pace comes from a recent race VDOT, or 6 seconds per 400 m slower than R (4th ed. p. 181).",
      "Phase IV: races most weekends. Back-to-back Q days are preferred before a Saturday race (4th ed. p. 182).",
      "Caps per session: R at most the lesser of 5% of the week and 8 km (5 miles). I the lesser of 8% and 10 km. T the lesser of 10% and 24 km (15 miles), with 5 km (3 miles) the least (3rd ed. p. 243). Daniels gives the same I and T caps in his 2013 Twin City Track Club lecture.",
    ],
    sources: [
      {
        label: "Daniels' Running Formula, 3rd ed. (2014), preview",
        url: DANIELS_3RD,
      },
      {
        label: "Daniels' Running Formula, 4th ed. (2021), preview",
        url: DANIELS_4TH,
      },
      {
        label: "Jack Daniels, Types of training (Twin City Track Club, 2013)",
        url: "https://www.youtube.com/watch?v=ocKEkb_jQx4",
      },
    ],
  },
  {
    title: "Magness: mile to 5K for amateurs",
    how: "Heard: Steve Magness's own videos, transcripts read. He coaches cross country at the University of Houston.",
    points: [
      "Run 4 to 7 days a week, mostly 45 to 60 minutes, where he says the aerobic gain is.",
      "One session a week just under threshold, building from 15 to 25 or 30 minutes in any split. One fast session, such as 15 × 200 m from 5K pace down to 3K pace.",
      "For the mile to 5K he does not think a weekly long run is needed. One every 2 or 3 weeks is enough.",
      "Race-specific work at most once every 10 days. In the last 4 to 6 weeks, a session at 8 or 9 out of 10 comes once a week at most.",
    ],
    sources: [
      {
        label: "Steve Magness, Under 50 miles a week (21 Apr 2026)",
        url: "https://www.youtube.com/watch?v=aVo-z_yqmzw",
      },
      {
        label: "On Coaching #63, How to train for the 5K (7 Jan 2018)",
        url: "https://www.youtube.com/watch?v=ZpGrfPajbNY",
      },
      {
        label: "Steve Magness, Periodization masterclass (16 Jan 2026)",
        url: "https://www.youtube.com/watch?v=mwT592SpZiI",
      },
    ],
  },
  {
    title: "Professional and college coaches",
    how: "Heard: each coach in his own words, transcripts read, unless the line says reported.",
    points: [
      "Jerry Schumacher (Bowerman Track Club): workouts Tuesday and Friday, a long run Sunday, recovery days between. The cycle can stretch to 10 or 12 days and always ends with the long run.",
      "Dathan Ritzenhein (On Athletics Club): for an amateur with a job, two sessions a week, Wednesday and Saturday, over double threshold days. His 5 to 7 hour week adds 60-minute runs with strides on the other days.",
      "Sean Brosnan (Newbury Park, then USC): 7 to 8 × 1 km near 5K pace with about 3 minutes rest. Long runs cycle hard, medium, and easy over 3 weeks.",
      "Joe Vigil: at least 60% of the season is base. Threshold pace is mile pace plus 25 seconds a km (40 seconds a mile), building from 3 toward 16 km. The audio garbles which day each session falls on.",
      "Mike Smith (Northern Arizona), reported by LetsRun, not in his words: double threshold almost every Tuesday, paced by breathing.",
    ],
    sources: [
      {
        label: "Jerry Schumacher Q&A (22 May 2020)",
        url: "https://www.youtube.com/watch?v=qj2RIyuuXAY",
      },
      {
        label: "Dathan Ritzenhein, 10 rules after 40 (16 Oct 2026)",
        url: "https://www.youtube.com/watch?v=KaIHoIhr1VQ",
      },
      {
        label: "Sean Brosnan on VO2max (23 Nov 2026)",
        url: "https://www.youtube.com/watch?v=0BkKM02Nao8",
      },
      {
        label: "Joe Vigil clinic talk (McMillan Running)",
        url: "https://www.youtube.com/watch?v=ZkQix06bT68",
      },
      {
        label: "LetsRun, From Norway to Flagstaff (14 Jun 2023)",
        url: "https://www.letsrun.com/news/2023/06/from-norway-to-flagstaff-how-double-threshold-training-is-taking-over-the-world/",
      },
    ],
  },
  {
    title: "Pfitzinger and Latter: 5K schedules",
    how: "Read: Google Books search snippets only. The schedule pages do not show.",
    points: [
      "Faster Road Racing (2015) gives three 12-week 5K schedules: 48 to 64, 72 to 89, and 97 to 113 km a week, each peaking 3 weeks before the race (p. 179).",
      "Below 40 km a week, build a base first with the chapter 8 schedule.",
    ],
    sources: [
      {
        label: "Faster Road Racing, preview",
        url: "https://books.google.com/books?id=xxQxBQAAQBAJ",
      },
    ],
  },
  {
    title: "Where they agree, and why the USMA sample program was dropped",
    how: "Comparison of the notes above.",
    points: [
      "Two or three hard days a week, with easy running between them.",
      "Threshold work in the week. The US Military Academy (USMA) sample program, which this console used until 14 Dec 2026, has none.",
      "Phases that move from easy running and strides, to repetitions, to intervals and threshold, to races. The USMA sample program is one week.",
      "The console now runs the mileage build toward Daniels' plan in its place.",
      "Each session sized to the week. The USMA sample program's 400s and 800s pass Daniels' caps at 4 hours a week.",
      "The long run splits them: Daniels and Schumacher hold one weekly. Magness says the mile to 5K does not need one every week.",
    ],
    sources: [],
  },
  {
    title: "Check in your books",
    how: "Pages these notes could not see, or could only half see.",
    points: [
      "Daniels 4th ed. Table 12.1, weeks 9 to 20 (the 30-mile plan, 48 km a week). The preview shows weeks 1 to 8 and 21 to 24.",
      "Daniels 4th ed. Table 12.2 (the 45-mile plan, 72 km) and pp. 186 to 188 (the 60-mile plan, 97 km), and the guidance on doubles.",
      "Daniels 3rd ed. p. 162, the rest of the phase I introduction.",
      "Whether the 4th ed. changed the R and T caps of 3rd ed. p. 243. Only the I cap was seen in the 4th ed. (p. 63).",
      "Faster Road Racing 5K chapter from p. 173: the daily schedules and long run lengths.",
      "Magness, The Science of Running: the sample programs for 800 m to 5K.",
    ],
    sources: [],
  },
];

export default function PlanResearchCard() {
  const inPart = useInPart();
  return (
    <Card
      variant="outlined"
      component="section"
      aria-label={inPart ? undefined : "Plan research"}
    >
      <CardContent>
        {!inPart && (
          <Typography variant="h6">Plan research: 2-mile and 5K</Typography>
        )}
        <Typography variant="body2" sx={{ color: "text.secondary", mb: 1 }}>
          Notes taken 14 Dec 2026 from coaches in their own words and the
          publishers&apos; previews of the books. The books themselves were not
          read. Each topic says how its notes were taken.
        </Typography>
        <Typography variant="body2" sx={{ mb: 2 }}>
          <strong>Your path:</strong> build to 72 to 97 km a week, then run a
          Daniels plan.
        </Typography>
        <Typography variant="body2" sx={{ mb: 2 }}>
          <Link href={NOTION_PAGE} target="_blank" rel="noopener noreferrer">
            Open the full notes in Notion
          </Link>
          , with a checklist of pages to check in your books.
        </Typography>
        {TOPICS.map((topic, index) => (
          <Accordion
            key={topic.title}
            defaultExpanded={index === 0}
            disableGutters
            variant="outlined"
          >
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
              <Typography
                variant="body2"
                sx={{ color: "text.secondary", mb: 1 }}
              >
                {topic.how}
              </Typography>
              <Typography component="ul" variant="body2" sx={{ pl: 2.5, m: 0 }}>
                {topic.points.map((point) => (
                  <li key={point}>{point}</li>
                ))}
              </Typography>
              {topic.sources.length > 0 && (
                <Typography
                  component="ul"
                  variant="body2"
                  sx={{ pl: 2.5, mt: 1, mb: 0 }}
                  aria-label={`${topic.title} sources`}
                >
                  {topic.sources.map((source) => (
                    <li key={source.url}>
                      <Link
                        href={source.url}
                        target="_blank"
                        rel="noopener noreferrer"
                      >
                        {source.label}
                      </Link>
                    </li>
                  ))}
                </Typography>
              )}
            </AccordionDetails>
          </Accordion>
        ))}
      </CardContent>
    </Card>
  );
}

function slug(text: string): string {
  return text.toLowerCase().replace(/[^a-z0-9]+/g, "-");
}
