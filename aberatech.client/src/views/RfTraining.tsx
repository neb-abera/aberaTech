import PageShell from "../components/PageShell";
import TrainingPlan from "../features/rf-training/components/TrainingPlan";
import { copy } from "../features/rf-training/core/plan";
import { entryFor } from "../site/sections";

const entry = entryFor("/rf-training");

/**
 * A reading page at md width: it is a checklist and prose, not a board.
 */
export default function RfTraining(props: { disableCustomTheme?: boolean }) {
  return (
    <PageShell
      {...props}
      title={entry.title}
      intro={copy.intro}
      note={copy.note}
      maxWidth="md"
    >
      <TrainingPlan />
    </PageShell>
  );
}
