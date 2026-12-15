import PageShell from "../components/PageShell";
import FitnessPanel from "../features/fitness/components/FitnessPanel";

/**
 * The one page layout, as every other content page uses. This page used to
 * assemble its own chrome, which left it the only page on the site with no
 * footer — so once a visitor arrived there was nothing to click but Back.
 */
export default function Fitness(props: { disableCustomTheme?: boolean }) {
  return (
    <PageShell
      {...props}
      // Data tables in two columns: the default lg width cut the Goals
      // tables at their Forecast column on a desktop.
      maxWidth="xl"
      title="Athlete console"
      intro="Verified training data in, sourced predictions out. Adjust the hours and the bodyweight to see where the fitness lands. Or name the goal and the date, and see what it costs."
    >
      <FitnessPanel />
    </PageShell>
  );
}
