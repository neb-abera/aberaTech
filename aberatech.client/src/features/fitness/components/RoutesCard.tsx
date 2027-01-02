import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
import Link from "@mui/material/Link";
import Stack from "@mui/material/Stack";
import Typography from "../../../components/Words";
import { useInPart } from "./Part";

/**
 * The routes saved as Garmin Connect courses and sent to his Forerunner on
 * 20 and 21 Dec 2026. Each group and row leads with where the run starts and
 * how far it is, as he asked on 21 Dec 2026. Drive distance, in km, and time come
 * from Google Maps, from his saved Home, on Mon 21 Dec 2026 at 10:00 AM: the
 * shortest route offered, with Maps' time for it. Certified courses were
 * drawn from their USATF certificates on OpenStreetMap centerlines. Trail
 * courses are his own copies of public courses, named "Trail: ..." so the
 * watch's course list tells them from the time trials. Each name opens the
 * course in Garmin Connect, where Send to Device loads it again.
 */
export type Drive = { km: number; min: number };

export type CertifiedCourse = {
  /** The name on the watch and in Garmin Connect. */
  name: string;
  distance: string;
  certificate: string;
  courseId: number;
  garminKm: number;
  /** Exact start, then the way to the turnaround and back. */
  route: string;
};

export type StartArea = {
  area: string;
  drive: Drive;
  /** Where to park and find the start. */
  start: string;
  courses: CertifiedCourse[];
};

export type TrailRoute = {
  name: string;
  courseId: number;
  km: number;
  start: string;
  drive: Drive;
};

/**
 * From the approved DC time trial courses guide (20 Dec 2026), read from each
 * USATF certificate. Each URL opens the certificate PDF, whose map shows the
 * start, the turnaround, and every mark.
 */
export type Certificate = {
  url: string;
  until: number;
  marks: string;
  surface: string;
  drawbacks: string;
};

const pdf = (type: "m" | "l", id: string | number) =>
  `https://certifiedroadraces.com/certificate/generate-view.php/?type=${type}&id=${id}`;

export const CERTIFICATES: Record<string, Certificate> = {
  DC24001RT: {
    url: pdf("m", 3022),
    until: 2034,
    marks: 'Miles 1 and 4, 2, 2.5, and 3, plus both turnarounds, painted "AL".',
    surface: "Paved and flat.",
    drawbacks: "Ohio Dr is open to cars at 24 km/h.",
  },
  DC20007RT: {
    url: pdf("m", 710),
    until: 2030,
    marks:
      'Miles 1 and 2, painted "J". They match race distance on the first lap only.',
    surface: "Paved, 1 to 3 m elevation.",
    drawbacks: "Cars at 24 km/h. A marathon is 6 laps of the same road.",
  },
  DC20006RT: {
    url: pdf("m", 704),
    until: 2030,
    marks:
      'Mile 1 at parking bay 12 and mile 2 near bay 20. The turnaround is marked "M/10".',
    surface: "Paved, 1 to 3 m elevation.",
    drawbacks: "Cars at 24 km/h.",
  },
  DC24008RT: {
    url: pdf("m", 3524),
    until: 2034,
    marks:
      'Miles 1 to 3, painted "C", at parking bays 23 and 22 and about 229 m past the Inlet Bridge.',
    surface: "Paved, 1.2 to 3.5 m elevation. Runners may use the full road.",
    drawbacks: "Ohio Dr is open to cars at 24 km/h.",
  },
  DC17007RT: {
    url: pdf("l", "DC17007RT"),
    until: 2027,
    marks: 'Each mile and the 5 km point, painted "V".',
    surface: "Paved, 1 to 3 m elevation.",
    drawbacks: "The certificate expires in 2027. Cars at 24 km/h.",
  },
  DC21001RT: {
    url: pdf("m", 880),
    until: 2031,
    marks:
      "No race marks. Use the National Park Service mileposts the map shows. Both turnarounds are iron pipes at ground level.",
    surface: "99.8% gravel, 12 to 35 m elevation. No cars.",
    drawbacks:
      "Gravel is slower than pavement. The iron pipes are hard to find.",
  },
  MD19009NP: {
    url: pdf("l", "MD19009NP"),
    until: 2029,
    marks: "Miles 1 to 3, tied to numbered Pepco poles.",
    surface:
      "Paved, gentle grade. Bridges over Massachusetts Ave and River Rd, so no road crossings.",
    drawbacks: "Busy with cyclists.",
  },
};

const garmin = (id: number) => `https://connect.garmin.com/app/course/${id}`;
const driveText = (d: Drive) => `${d.km.toFixed(1)} km, ${d.min} min drive`;

export const TIME_TRIAL_PAGE =
  "https://claude.ai/artifact/UoWGAJp9Pv6TqrNUWYTavB";
export const TRAIL_PAGE = "https://claude.ai/artifact/WjzhEpix8xfVZ5WVKKHXLA";

export const START_AREAS: StartArea[] = [
  {
    area: "Hains Point, East Potomac Park",
    drive: { km: 7.6, min: 14 },
    start:
      "Park on Ohio Dr SW by the golf course. Every start is within 40 m of the gate on the channel side of Ohio Dr. Each runs south along the Washington Channel, around Hains Point, and north on the river side to a turnaround.",
    courses: [
      {
        name: "Hains Pt 5 mi DC24001RT",
        distance: "5 mi",
        certificate: "DC24001RT",
        courseId: 535485263,
        garminKm: 8.02,
        route:
          "Start at the first light pole 32 m south of the gate. Turn 15 m south of the river-side gate. On the way out, run into the picnic loop 68 m west of Ohio Dr and back. Garmin does not draw it and reads 137 m short.",
      },
      {
        name: "Hains Pt 10 mi DC24001RT",
        distance: "10 mi",
        certificate: "DC24001RT",
        courseId: 535485264,
        garminKm: 16.05,
        route: "The 5 mi twice, with the picnic loop on each outbound leg.",
      },
      {
        name: "Hains Pt Half 3 laps DC20007RT",
        distance: "Half marathon",
        certificate: "DC20007RT",
        courseId: 535485265,
        garminKm: 21.4,
        route:
          "Start at the storm grate 21 m south of the gateposts. Turn 31 m north of parking bay 22. 3 laps of 7.03 km.",
      },
      {
        name: "Hains Pt Marathon 6 laps DC20007RT",
        distance: "Marathon",
        certificate: "DC20007RT",
        courseId: 535485266,
        garminKm: 42.79,
        route: "The half's lap, 6 times.",
      },
      {
        name: "Hains Pt Marathon 5 laps DC20006RT",
        distance: "Marathon",
        certificate: "DC20006RT",
        courseId: 535485267,
        garminKm: 42.8,
        route:
          "Start 3 m north of the gateposts, by the golf course parking entrance. Turn at the parking area near Buckeye Dr. 5 laps of 8.44 km.",
      },
    ],
  },
  {
    area: "West Potomac Park",
    drive: { km: 7.7, min: 15 },
    start:
      "Park on Ohio Dr SW between the Lincoln and Jefferson Memorials. Both courses cross the Inlet Bridge into East Potomac Park and run the river side.",
    courses: [
      {
        name: "W Potomac Park 5K DC24008RT",
        distance: "5K",
        certificate: "DC24008RT",
        courseId: 535485179,
        garminKm: 5.08,
        route:
          "Start on Ohio Dr 46 m northwest of ballfield backstop 4, north of the Inlet Bridge. Turn 20 m north of parking bay 18.",
      },
      {
        name: "Lincoln Mem 10K DC17007RT",
        distance: "10K",
        certificate: "DC17007RT",
        courseId: 535485198,
        garminKm: 10.15,
        route:
          "Start on Ohio Dr 134 m southeast of the crosswalk by the Ericsson Memorial, 10.0 km and 15 min from home. Run around Hains Point and north on the channel side. Go around the island at the turn, and return through the bus loop at Hains Point. Garmin draws neither.",
      },
    ],
  },
  {
    area: "Fletchers Cove, C&O towpath",
    drive: { km: 16.9, min: 25 },
    start:
      "Park at Fletchers Boathouse, 4940 Canal Rd NW. Start at the northwest end of the footbridge railing at the boat ramp.",
    courses: [
      {
        name: "Fletchers Cove Half DC21001RT",
        distance: "Half marathon",
        certificate: "DC21001RT",
        courseId: 535485269,
        garminKm: 21.19,
        route:
          "Upstream on the towpath, under I-495, to the turn 155 m east of the Billy Goat Trail sign by the old bridge piers. Back the same way.",
      },
      {
        name: "Fletchers Cove Marathon DC21001RT",
        distance: "Marathon",
        certificate: "DC21001RT",
        courseId: 535485272,
        garminKm: 42.38,
        route: "The half course twice.",
      },
    ],
  },
  {
    area: "Capital Crescent Trail at River Rd, Bethesda",
    drive: { km: 25.9, min: 37 },
    start:
      "Start on the trail just south of the River Rd bridge, 12.2 m from the square drain.",
    courses: [
      {
        name: "CCT River Rd 5K MD19009NP",
        distance: "5K",
        certificate: "MD19009NP",
        courseId: 535485273,
        garminKm: 5.0,
        route:
          "South on the trail to the stacked rail ties just north of the Dalecarlia Tunnel and MacArthur Blvd. Back the same way.",
      },
    ],
  },
];

export const CERTIFIED: CertifiedCourse[] = START_AREAS.flatMap(
  (a) => a.courses,
);

export const TRAILS: TrailRoute[] = [
  {
    name: "Trail: Potomac Heritage and C&O loop",
    courseId: 535543343,
    km: 13.73,
    start: "Theodore Roosevelt Island lot, George Washington Pkwy",
    drive: { km: 12.9, min: 15 },
  },
  {
    name: "Trail: Rock Creek Valley and Ridge",
    courseId: 535543347,
    km: 15.98,
    start: "Rock Creek Park Nature Center, 5200 Glover Rd NW",
    drive: { km: 14.3, min: 35 },
  },
  {
    name: "Trail: Great Falls MD Overlook and Billy Goat A",
    courseId: 535543338,
    km: 7.11,
    start: "Great Falls Tavern, C&O Canal NHP, Potomac MD",
    drive: { km: 36.5, min: 37 },
  },
  {
    name: "Trail: Great Falls VA",
    courseId: 535543337,
    km: 5.45,
    start: "Great Falls Park visitor center, McLean VA",
    drive: { km: 36.7, min: 37 },
  },
  {
    name: "Trail: Schaeffer Farm 10K",
    courseId: 535543346,
    km: 10.57,
    start: "Schaeffer Farm trailhead, Seneca Creek State Park, Germantown MD",
    drive: { km: 64.9, min: 55 },
  },
  {
    name: "Trail: Sugarloaf Loop",
    courseId: 535543339,
    km: 10.71,
    start: "Sugarloaf Mountain base, Dickerson MD",
    drive: { km: 79.2, min: 65 },
  },
  {
    name: "Trail: Maryland Heights",
    courseId: 535543344,
    km: 7.79,
    start: "Sandy Hook Rd trailhead across the river from Harpers Ferry",
    drive: { km: 114.7, min: 80 },
  },
];

const muted = { color: "text.secondary" } as const;

function CourseDetail({ cert }: { cert: Certificate }) {
  return (
    <>
      <Typography variant="body2" sx={muted}>
        <b>Marks:</b> {cert.marks}
      </Typography>
      <Typography variant="body2" sx={muted}>
        <b>Surface:</b> {cert.surface} <b>Drawbacks:</b> {cert.drawbacks}
      </Typography>
      <Link
        href={cert.url}
        target="_blank"
        rel="noopener noreferrer"
        variant="body2"
      >
        Certificate and map (PDF), certified through {cert.until}
      </Link>
    </>
  );
}

function CourseLink({ id, children }: { id: number; children: string }) {
  return (
    <Link
      href={garmin(id)}
      target="_blank"
      rel="noopener noreferrer"
      variant="body2"
      sx={{ fontWeight: 600 }}
    >
      {children}
    </Link>
  );
}

export default function RoutesCard() {
  const inPart = useInPart();
  return (
    <Card variant="outlined">
      <CardContent>
        {!inPart && <Typography variant="h6">Routes on your watch</Typography>}
        <Typography variant="body2" sx={{ ...muted, mb: 2 }}>
          17 courses are starred in Garmin Connect and on your Forerunner 970.
          Drives are from home on Google Maps, Mon 21 Dec 2026 at 10:00 AM. A
          course name opens it in Garmin Connect, where Send to Device loads it
          again.
        </Typography>

        <Typography variant="subtitle2" component="h3">
          Certified time trials, by start
        </Typography>
        <Typography variant="body2" sx={{ ...muted, mb: 1 }}>
          Each course links its certificate. Its map shows the start, the
          turnaround, and every mark. The marks come from the certificates, and
          nobody has walked them to check which are still visible. Log a run at
          the certified distance with the watch&apos;s time. Garmin reads up to
          1.5% long.{" "}
          <Link
            href={TIME_TRIAL_PAGE}
            target="_blank"
            rel="noopener noreferrer"
          >
            Course guide
          </Link>
        </Typography>

        <Stack spacing={2.5}>
          {START_AREAS.map((a) => (
            <section key={a.area}>
              <Typography
                variant="body1"
                component="h4"
                sx={{ fontWeight: 700 }}
              >
                {a.area}
              </Typography>
              <Typography variant="body2" sx={{ fontWeight: 600 }}>
                {driveText(a.drive)}
              </Typography>
              <Typography variant="body2" sx={{ ...muted, mb: 1 }}>
                {a.start}
              </Typography>
              <Stack
                component="ul"
                spacing={1}
                sx={{ pl: 0, m: 0, listStyle: "none" }}
              >
                {a.courses.map((c) => (
                  <li key={c.courseId}>
                    <CourseLink id={c.courseId}>{c.distance}</CourseLink>
                    <Typography variant="body2" component="span" sx={muted}>
                      {` · ${c.certificate} · Garmin reads ${c.garminKm.toFixed(2)} km`}
                    </Typography>
                    <Typography variant="body2" sx={muted}>
                      {c.route}
                    </Typography>
                    <CourseDetail cert={CERTIFICATES[c.certificate]} />
                  </li>
                ))}
              </Stack>
            </section>
          ))}
        </Stack>

        <Typography variant="subtitle2" component="h3" sx={{ mt: 3 }}>
          Trail runs, nearest first
        </Typography>
        <Typography variant="body2" sx={{ ...muted, mb: 1 }}>
          Each name starts with Trail, as on the watch.{" "}
          <Link href={TRAIL_PAGE} target="_blank" rel="noopener noreferrer">
            Trail guide
          </Link>
        </Typography>
        <Stack
          component="ul"
          spacing={1}
          sx={{ pl: 0, m: 0, listStyle: "none" }}
        >
          {TRAILS.map((t) => (
            <li key={t.courseId}>
              <CourseLink id={t.courseId}>{t.name}</CourseLink>
              <Typography variant="body2" sx={{ fontWeight: 600 }}>
                {`${t.km.toFixed(1)} km route · ${driveText(t.drive)}`}
              </Typography>
              <Typography variant="body2" sx={muted}>
                Start: {t.start}
              </Typography>
            </li>
          ))}
        </Stack>
      </CardContent>
    </Card>
  );
}
