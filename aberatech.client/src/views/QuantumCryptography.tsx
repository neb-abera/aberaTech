import PageShell from "../components/PageShell";
import StudyPlan from "../features/quantum-cryptography/components/StudyPlan";
import { copy } from "../features/quantum-cryptography/core/plan";
import { entryFor } from "../site/sections";

const entry = entryFor("/quantum-cryptography");

/**
 * A reading page at md width: it is a checklist and prose, not a board.
 */
export default function QuantumCryptography(props: {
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
