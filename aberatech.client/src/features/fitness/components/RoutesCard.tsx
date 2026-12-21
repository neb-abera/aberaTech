import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
import Link from "@mui/material/Link";
import Stack from "@mui/material/Stack";
import Typography from "@mui/material/Typography";
import { useInPart } from "./Part";

/**
 * The routes saved as Garmin Connect courses and sent to his Forerunner on
 * 20 and 21 Dec 2026. Certified courses were drawn from their USATF
 * certificates on OpenStreetMap centerlines, so start and turnaround sit
 * where the certificate puts them. Trail courses are his own copies of
 * public courses, named "Trail: ..." so the watch's course list tells them
 * from the time trials. Each name opens the course in Garmin Connect, where
 * Send to Device loads it again.
 */
export type WatchRoute = {
  name: string;
  courseId: number;
  distance: string;
  garminKm: number;
  note?: string;
};

const garmin = (id: number) => `https://connect.garmin.com/app/course/${id}`;

export const TIME_TRIAL_PAGE =
  "https://claude.ai/artifact/UoWGAJp9Pv6TqrNUWYTavB";
export const TRAIL_PAGE = "https://claude.ai/artifact/WjzhEpix8xfVZ5WVKKHXLA";

export const CERTIFIED: WatchRoute[] = [
  {
    name: "Ohio Drive 5K, DC24008RT",
    courseId: 535485179,
    distance: "5 km",
    garminKm: 5.08,
    note: "Out-and-back on Ohio Drive. Painted marks carry the letter C.",
  },
  {
    name: "Veterans Day 10K, DC17007RT",
    courseId: 535485198,
    distance: "10 km",
    garminKm: 10.15,
    note: "Go around the island at the turnaround, and back through the bus loop at Hains Point. Neither is drawn. Marks carry V.",
  },
  {
    name: "Al Lewis 5 Mile, DC24001RT",
    courseId: 535485263,
    distance: "5 mi",
    garminKm: 8.02,
    note: "Run the picnic loop 224 ft west of Ohio Drive on the way out. It is not drawn, so Garmin reads 137 m short. Marks carry AL.",
  },
  {
    name: "Al Lewis 10 Mile, DC24001RT",
    courseId: 535485264,
    distance: "10 mi",
    garminKm: 16.05,
    note: "The 5 mile twice, with the picnic loop on each outbound leg.",
  },
  {
    name: "Inside the Gate Half, DC20007RT",
    courseId: 535485265,
    distance: "21.0975 km",
    garminKm: 21.4,
    note: "3 laps of 7.03 km. Marks carry J.",
  },
  {
    name: "Inside the Gate Marathon, DC20007RT",
    courseId: 535485266,
    distance: "42.195 km",
    garminKm: 42.79,
    note: "6 laps of 7.03 km.",
  },
  {
    name: "East Potomac Park Marathon, DC20006RT",
    courseId: 535485267,
    distance: "42.195 km",
    garminKm: 42.8,
    note: "5 laps of 8.44 km. The river-side turnaround is marked M/10.",
  },
  {
    name: "Potomac River Half, DC21001RT",
    courseId: 535485269,
    distance: "21.0975 km",
    garminKm: 21.19,
    note: "C&O towpath from the Fletchers Cove footbridge. Turn 170 yd east of the Billy Goat Trail sign.",
  },
  {
    name: "Potomac River Marathon, DC21001RT",
    courseId: 535485272,
    distance: "42.195 km",
    garminKm: 42.38,
    note: "The half run twice.",
  },
  {
    name: "Capital Crescent 5K, MD19009NP",
    courseId: 535485273,
    distance: "5 km",
    garminKm: 5.0,
    note: "Start just south of the River Road bridge. Turn at the double-stacked rail ties north of MacArthur Boulevard.",
  },
];

export const TRAILS: WatchRoute[] = [
  {
    name: "Trail: Rock Creek Valley and Ridge",
    courseId: 535543347,
    distance: "15.98 km",
    garminKm: 15.98,
  },
  {
    name: "Trail: Great Falls MD Overlook and Billy Goat A",
    courseId: 535543338,
    distance: "7.11 km",
    garminKm: 7.11,
    note: "From Great Falls Tavern.",
  },
  {
    name: "Trail: Great Falls VA",
    courseId: 535543337,
    distance: "5.45 km",
    garminKm: 5.45,
    note: "Virginia side.",
  },
  {
    name: "Trail: Potomac Heritage and C&O loop",
    courseId: 535543343,
    distance: "13.73 km",
    garminKm: 13.73,
  },
  {
    name: "Trail: Sugarloaf Loop",
    courseId: 535543339,
    distance: "10.71 km",
    garminKm: 10.71,
  },
  {
    name: "Trail: Maryland Heights",
    courseId: 535543344,
    distance: "7.79 km",
    garminKm: 7.79,
  },
  {
    name: "Trail: Schaeffer Farm 10K",
    courseId: 535543346,
    distance: "10.57 km",
    garminKm: 10.57,
  },
];

function RouteList({
  routes,
  certified,
}: {
  routes: WatchRoute[];
  certified: boolean;
}) {
  return (
    <Stack component="ul" spacing={1} sx={{ pl: 0, m: 0, listStyle: "none" }}>
      {routes.map((route) => (
        <li key={route.courseId}>
          <Link
            href={garmin(route.courseId)}
            target="_blank"
            rel="noopener noreferrer"
            variant="body2"
            sx={{ fontWeight: 600 }}
          >
            {route.name}
          </Link>
          <Typography
            variant="body2"
            component="span"
            sx={{ color: "text.secondary" }}
          >
            {certified
              ? ` · ${route.distance} certified · Garmin reads ${route.garminKm.toFixed(2)} km`
              : ` · ${route.distance}`}
          </Typography>
          {route.note && (
            <Typography variant="body2" sx={{ color: "text.secondary" }}>
              {route.note}
            </Typography>
          )}
        </li>
      ))}
    </Stack>
  );
}

export default function RoutesCard() {
  const inPart = useInPart();
  return (
    <Card variant="outlined">
      <CardContent>
        {!inPart && <Typography variant="h6">Routes on your watch</Typography>}
        <Typography variant="body2" sx={{ color: "text.secondary", mb: 2 }}>
          These 17 courses are starred in Garmin Connect and were sent to your
          Forerunner 970 on 20 and 21 Dec 2026. Each loads at the watch&apos;s
          next sync. A name opens its course, where Send to Device loads it
          again.
        </Typography>

        <Typography variant="subtitle2" component="h3">
          Certified time trial courses
        </Typography>
        <Typography variant="body2" sx={{ color: "text.secondary", mb: 1 }}>
          Each is drawn from its USATF certificate: start, turnaround, and mile
          points where the certificate puts them. Garmin measures the road
          centerline, so it reads up to 1.5% long. Log a run here at the
          certified distance with the watch&apos;s time.{" "}
          <Link
            href={TIME_TRIAL_PAGE}
            target="_blank"
            rel="noopener noreferrer"
          >
            Course guide
          </Link>
        </Typography>
        <RouteList routes={CERTIFIED} certified />

        <Typography variant="subtitle2" component="h3" sx={{ mt: 3 }}>
          Trail runs
        </Typography>
        <Typography variant="body2" sx={{ color: "text.secondary", mb: 1 }}>
          Each name starts with Trail, as on the watch. Each is your copy of a
          public course another runner drew, checked against the trail.{" "}
          <Link href={TRAIL_PAGE} target="_blank" rel="noopener noreferrer">
            Trail guide
          </Link>
        </Typography>
        <RouteList routes={TRAILS} certified={false} />
      </CardContent>
    </Card>
  );
}
