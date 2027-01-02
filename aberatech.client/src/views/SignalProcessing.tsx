import PageShell from "../components/PageShell";
import StudyPlan from "../features/signal-processing/components/StudyPlan";
import { copy } from "../features/signal-processing/core/plan";
import { entryFor } from "../site/sections";

const entry = entryFor("/signal-processing");

/**
 * A reading page at md width: it is a checklist and prose, not a board.
 */
export default function SignalProcessing(props: {
  disableCustomTheme?: boolean;
}) {
  return (
    <PageShell
      {...props}
      title={entry.title}
      intro={copy.intro}
      note={copy.note}
      maxWidth="md"
    >
      <StudyPlan />
    </PageShell>
  );
}
