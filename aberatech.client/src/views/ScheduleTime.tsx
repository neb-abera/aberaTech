import * as React from "react";
import PageShell from "../components/PageShell";
import type { ScheduleMode } from "../features/scheduling/components/SchedulePanel";
import SchedulePanel from "../features/scheduling/components/SchedulePanel";

// The queue is named only while one is open. A visitor who reads about a queue
// and finds only a calendar has to work out where it went.
const INTRO: Record<ScheduleMode, string | undefined> = {
  slots: "Pick a time from my calendar.",
  queue: "The queue is open. Join it and I will work down the line.",
  unavailable: undefined,
};

export default function ScheduleTime(props: { disableCustomTheme?: boolean }) {
  const [mode, setMode] = React.useState<ScheduleMode | null>(null);
  return (
    <PageShell
      {...props}
      maxWidth="md"
      title="Schedule time with me"
      // A blank line holds the intro's place while the schedule loads, so
      // the calendar does not jump down when the words arrive.
      intro={mode ? INTRO[mode] : "\u00a0"}
    >
      <SchedulePanel onModeChange={setMode} />
    </PageShell>
  );
}
