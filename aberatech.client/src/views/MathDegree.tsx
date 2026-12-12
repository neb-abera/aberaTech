import PageShell from "../components/PageShell";
import TrainingPanel from "../features/training/components/TrainingPanel";
import { degreeSyllabus } from "../features/training/core/degree";

/**
 * A self-study mathematics degree on the course player. The page keeps the
 * order, the reviews, the checks, and the record. The teaching lives in the
 * books, the lectures, and Math Academy.
 */
export default function MathDegree(props: { disableCustomTheme?: boolean }) {
  return (
    <PageShell
      {...props}
      maxWidth="md"
      title="Math degree"
      intro="A self-study mathematics degree in the University of Maryland's course order, from calculus through analysis, algebra, and topology. Full time, when I study."
      note="The material lives in the books on the Books tab, MIT OpenCourseWare, and Math Academy. This page keeps the order, what is next, the reviews and checks, and my record."
    >
      <TrainingPanel from={degreeSyllabus} />
    </PageShell>
  );
}
