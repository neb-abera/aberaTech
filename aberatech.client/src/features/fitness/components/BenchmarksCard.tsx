import Box from "@mui/material/Box";
import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
import Link from "@mui/material/Link";
import Table from "@mui/material/Table";
import TableBody from "@mui/material/TableBody";
import TableCell from "@mui/material/TableCell";
import TableHead from "@mui/material/TableHead";
import TableRow from "@mui/material/TableRow";
import Typography from "@mui/material/Typography";
import { Link as RouterLink } from "react-router";
import {
  BENCHMARKS,
  D1_STANDARDS_URL,
  formatMark,
  LEVELS,
  ordinal,
  paceOf,
  placeFor,
  REGION_MEETS,
  REGION_RESULTS_URL,
  ROAD_RACES,
  ROAD_SHARES,
  STATE_MEET_URL,
} from "../core/benchmarks";
import { formatSeconds } from "../core/format";
import { useInPart } from "./Part";

function PaceLine({ seconds, meters }: { seconds: number; meters: number }) {
  const pace = paceOf(seconds, meters);
  return (
    <Typography
      variant="caption"
      component="div"
      sx={{ color: "text.secondary", whiteSpace: "nowrap" }}
    >
      {formatSeconds(pace.perKm)}/km · {formatSeconds(pace.perMile)}/mi
    </Typography>
  );
}

/**
 * Times to aim at: what good high school boys run on the track, and where
 * a time places among every man who finished a big road race.
 */
export default function BenchmarksCard() {
  const inPart = useInPart();
  return (
    <Card variant="outlined">
      <CardContent>
        {!inPart && <Typography variant="h6">Good times</Typography>}
        <Typography variant="subtitle1" component="h3">
          Track: high school varsity
        </Typography>
        <Typography variant="body2" sx={{ color: "text.secondary", mb: 1 }}>
          Varsity boys in Maryland class 4A, the state&apos;s largest schools,
          spring 2026, from the region meets up to the state champion, with one
          Division I program&apos;s walk-on standard beside them. Each region
          level is the median of the four regions. Under each time is its pace
          per km and per mile.
        </Typography>
        <Box
          role="region"
          aria-label="Good times table"
          tabIndex={0}
          sx={{ overflowX: "auto" }}
        >
          <Table size="small">
            <TableHead>
              <TableRow>
                <TableCell>Event</TableCell>
                {LEVELS.map((level) => (
                  <TableCell key={level.key} align="right">
                    {level.name}
                  </TableCell>
                ))}
              </TableRow>
            </TableHead>
            <TableBody>
              {BENCHMARKS.map((row) => (
                <TableRow key={row.event}>
                  <TableCell component="th" scope="row">
                    {row.event}
                  </TableCell>
                  {LEVELS.map((level) => {
                    const seconds = row.seconds[level.key];
                    return (
                      <TableCell key={level.key} align="right">
                        <strong>{formatMark(seconds)}</strong>
                        <PaceLine seconds={seconds} meters={row.meters} />
                      </TableCell>
                    );
                  })}
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </Box>
        <Box component="ul" sx={{ pl: 2.5, my: 1 }}>
          {LEVELS.map((level) => (
            <Typography component="li" variant="body2" key={level.key}>
              <strong>{level.name}:</strong> {level.meaning}.
            </Typography>
          ))}
        </Box>
        <Typography variant="body2" sx={{ color: "text.secondary" }}>
          Source: the{" "}
          <Link href={REGION_RESULTS_URL}>MPSSAA region results page</Link>,
          which links the official results of each meet:{" "}
          {REGION_MEETS.map((meet, i) => (
            <span key={meet.name}>
              {i > 0 && (i === REGION_MEETS.length - 1 ? ", and " : ", ")}
              <Link href={meet.url}>{meet.name}</Link>
            </span>
          ))}
          . A runner who ran prelims and finals counts once, at his faster time.
          State champions: the{" "}
          <Link href={STATE_MEET_URL}>2026 MPSSAA state meet results</Link>. D1
          walk-on:{" "}
          <Link href={D1_STANDARDS_URL}>
            Villanova&apos;s walk-on and scholarship standards
          </Link>
          . In the sprints the state champion beats it. In the 1600 m and 3200 m
          he does not. Men&apos;s open times only, never normed for age.
        </Typography>
        <Typography variant="subtitle1" component="h3" sx={{ mt: 3 }}>
          Road: every man who finished
        </Typography>
        <Typography variant="body2" sx={{ color: "text.secondary", mb: 1 }}>
          The finish time of the man at each share of the field, counted from
          the front, among all men who finished one large open race per
          distance.
        </Typography>
        <Typography
          variant="body2"
          sx={{ color: "text.secondary", mb: 1 }}
          data-testid="road-caveat"
        >
          Each row is a different race, so compare a time with the others in its
          own row. Across rows the fields differ. A marathon draws runners who
          trained for months. A large 5K draws walkers and first-timers as well.
          So the top 1% of the marathon field runs a faster pace than the top 1%
          of the 5K field, though the same runner slows as the distance grows.
          For one runner&apos;s equivalent time at another distance, enter a
          race in the{" "}
          <Link
            component={RouterLink}
            to="?tab=calculators&open=calculator#calculators-calculator"
          >
            Pace calculator
          </Link>
          .
        </Typography>
        <Box
          role="region"
          aria-label="Road times table"
          tabIndex={0}
          sx={{ overflowX: "auto" }}
        >
          <Table size="small">
            <TableHead>
              <TableRow>
                <TableCell>Event</TableCell>
                {ROAD_SHARES.map((share) => (
                  <TableCell key={share.key} align="right">
                    {share.name}
                  </TableCell>
                ))}
              </TableRow>
            </TableHead>
            <TableBody>
              {ROAD_RACES.map((race) => (
                <TableRow key={race.event}>
                  <TableCell component="th" scope="row">
                    {race.event}
                  </TableCell>
                  {ROAD_SHARES.map((share) => {
                    const seconds = race.seconds[share.key];
                    return (
                      <TableCell key={share.key} align="right">
                        <strong>{formatSeconds(seconds)}</strong>
                        <PaceLine seconds={seconds} meters={race.meters} />
                      </TableCell>
                    );
                  })}
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </Box>
        <Box component="ul" sx={{ pl: 2.5, my: 1 }}>
          {ROAD_RACES.map((race) => (
            <Typography component="li" variant="body2" key={race.event}>
              <strong>{race.event}:</strong> {race.race},{" "}
              {race.men.toLocaleString("en-US")} men. Top 10% is the{" "}
              {ordinal(placeFor("top10", race.men))} man. Source:{" "}
              <Link href={race.source.url}>{race.source.name}</Link>.
            </Typography>
          ))}
        </Box>
        <Typography variant="body2" sx={{ color: "text.secondary" }}>
          Times are chip times. A finisher listed with no sex is left out. I
          found no 5-mile race with a large open field, so 5 miles has no row.
        </Typography>
      </CardContent>
    </Card>
  );
}
