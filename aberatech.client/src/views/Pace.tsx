import PageShell from "../components/PageShell";
import PacePanel from "../features/pace/components/PacePanel";

/**
 * One vertical speed scale for building a feel for metric pace: min/km and
 * km/h beside min/mile, with world records, car speeds and my own marks.
 */
export default function Pace(props: { disableCustomTheme?: boolean }) {
  return (
    <PageShell
      {...props}
      maxWidth="md"
      title="Pace scale"
      intro="Pace per km and the treadmill speed that gives it, beside pace per mile."
    >
      <PacePanel />
    </PageShell>
  );
}
