import Box from "@mui/material/Box";
import Table from "@mui/material/Table";
import TableBody from "@mui/material/TableBody";
import TableCell from "@mui/material/TableCell";
import TableHead from "@mui/material/TableHead";
import TableRow from "@mui/material/TableRow";
import Typography from "../../../components/Words";
import type { BodyComposition } from "../core/api";
import { formatLbAsKg, lbToKg } from "../core/format";

export const BODY_FAT = "body-fat";
export const BODYWEIGHT = "bodyweight-lb";

/** A month and year, for a table that spans years. */
export function monthYear(on: string | null): string {
  if (!on) return "over 10 years";
  return new Date(`${on}T00:00:00Z`).toLocaleDateString("en-US", {
    month: "short",
    year: "numeric",
    timeZone: "UTC",
  });
}

/** The two sentences that say how the goals are tied. */
export function tiedSentence(b: BodyComposition): string {
  const parts = [
    `From ${b.readingPercent}% at ${formatLbAsKg(b.readingWeightLb)}, you carry ${formatLbAsKg(b.leanLb)} of lean mass.`,
    `${b.targetPercent}% body fat needs about ${formatLbAsKg(b.neededLb)} as most lifters cut, or ${formatLbAsKg(b.neededLeanHeldLb)} if you keep all your lean mass.`,
  ];
  if (b.leanForGoalAtWeightGoalLb > b.leanLb) {
    parts.push(
      `${b.targetPercent}% at your ${formatLbAsKg(b.weightGoalLb)} goal needs ${formatLbAsKg(b.leanForGoalAtWeightGoalLb)} of lean mass, ${formatLbAsKg(b.leanForGoalAtWeightGoalLb - b.leanLb)} more than today.`,
    );
  }
  return parts.join(" ");
}

/** A weekly rate, stored in pounds, as "0.68 kg a week". */
function rate(lbPerWeek: number): string {
  return `${lbToKg(lbPerWeek).toFixed(2)} kg a week`;
}

/**
 * The weights between now and the body fat goal, with the body fat and the
 * date of each. Shown in the Bodyweight and Body fat goal pages, where both
 * goals are set. Neb, 2026-12-17: the tie between the two was not plain.
 */
export default function WeightFatTable({ b }: { b: BodyComposition }) {
  return (
    <Box component="section" aria-label="Weight and body fat together">
      <Typography variant="subtitle1" component="h3">
        Weight and body fat together
      </Typography>
      <Typography variant="body2" sx={{ mb: 1 }}>
        {tiedSentence(b)}
      </Typography>
      <Box sx={{ overflowX: "auto" }}>
        <Table
          size="small"
          sx={{ "& td, & th": { py: 0.5, px: { xs: 0.5, sm: 1.5 } } }}
        >
          <TableHead>
            <TableRow>
              <TableCell sx={{ pl: 0 }}>Weight (kg)</TableCell>
              <TableCell align="right">Body fat, lifting (%)</TableCell>
              <TableCell align="right">Body fat, all lean kept (%)</TableCell>
              <TableCell align="right">At {rate(b.rateLbPerWeek)}</TableCell>
              <TableCell align="right" sx={{ pr: 0 }}>
                At {rate(b.planRateLbPerWeek)}
              </TableCell>
            </TableRow>
          </TableHead>
          <TableBody>
            {b.rows.map((r) => (
              <TableRow key={`${r.weightLb}-${r.label ?? ""}`}>
                <TableCell sx={{ pl: 0 }}>
                  {lbToKg(r.weightLb).toFixed(1)}
                  {r.label ? (
                    <Typography
                      component="span"
                      variant="caption"
                      color="text.secondary"
                    >
                      {" "}
                      {r.label}
                    </Typography>
                  ) : null}
                </TableCell>
                <TableCell align="right">{r.bodyFat}</TableCell>
                <TableCell align="right">{r.bodyFatLeanHeld}</TableCell>
                <TableCell align="right">{monthYear(r.on)}</TableCell>
                <TableCell align="right" sx={{ pr: 0 }}>
                  {monthYear(r.onPlanRate)}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </Box>
      <Typography
        variant="caption"
        color="text.secondary"
        component="p"
        sx={{ mt: 1 }}
      >
        Trend now: your weigh-ins with day-to-day water swings smoothed out,
        which the dates run from. The sentence above starts from your body fat
        reading at {formatLbAsKg(b.readingWeightLb)}. Body fat, lifting: 83% of
        each kilogram lost is fat when you lift through a cut (Heymsfield 2014).
        All lean kept: today's lean mass over the weight.{" "}
        {rate(b.rateLbPerWeek)} is your rate from here on the Bodyweight row,
        from your weigh-ins and your plan. {rate(b.planRateLbPerWeek)} is your
        plan's {rate(b.planLbPerWeek)} at the share dieters reach (Thomas 2013).
        Each kilogram of lean mass you gain raises the weight for{" "}
        {b.targetPercent}% by {(1 / (1 - b.targetPercent / 100)).toFixed(2)} kg.
      </Typography>
    </Box>
  );
}
