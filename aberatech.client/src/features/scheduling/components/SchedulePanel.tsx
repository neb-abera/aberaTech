import Alert from "@mui/material/Alert";
import Box from "@mui/material/Box";
import Button from "@mui/material/Button";
import CircularProgress from "@mui/material/CircularProgress";
import Stack from "@mui/material/Stack";
import Typography from "@mui/material/Typography";
import * as React from "react";
import { formatDay, formatTime, viewerZone } from "../core/format";
import { buildIcs } from "../core/ics";
import { useSchedule } from "../hooks/useSchedule";
import QueuePanel from "./QueuePanel";
import SlotList from "./SlotList";

/**
 * One page that decides for itself what it is.
 *
 * This is the whole reason the queue is not a separate application. A link to
 * "schedule time with me" has to be one link — it goes in an email signature and
 * in a text message to everybody at once, and it cannot be two links that the
 * reader is expected to choose between. So the server answers "what is
 * happening right now", and the page renders that: the queue when one is open,
 * otherwise the slots.
 */
/** What the page is showing, for the intro above it. */
export type ScheduleMode = "slots" | "queue" | "unavailable";

export default function SchedulePanel({
  onModeChange,
}: {
  onModeChange?: (mode: ScheduleMode) => void;
} = {}) {
  const {
    state,
    place,
    joined,
    closedOnMe,
    error,
    stale,
    loading,
    join,
    leave,
    book,
    booking,
    selectDate,
  } = useSchedule();

  // The confirmation sits above the calendar. On a phone the visitor has
  // scrolled down to the times, so it is brought into view.
  const confirmation = React.useRef<HTMLDivElement>(null);
  React.useEffect(() => {
    if (booking)
      confirmation.current?.scrollIntoView({
        behavior: "smooth",
        block: "center",
      });
  }, [booking]);

  const mode: ScheduleMode | null = !state
    ? null
    : state.mode === "unavailable"
      ? "unavailable"
      : state.mode === "queue" && state.queue
        ? "queue"
        : "slots";
  // With no day free there is nothing to pick from, and the page's intro says
  // to pick one. It is told the same as when booking is not set up.
  const nothingFree = mode === "slots" && !state?.availableDates?.length;
  React.useEffect(() => {
    if (mode) onModeChange?.(nothingFree ? "unavailable" : mode);
  }, [mode, nothingFree, onModeChange]);

  // A screen of room while the schedule loads. With the spinner alone the
  // footer drew 215 px from the top of a phone, and the slots then pushed it
  // down: a layout shift of 0.55 (Lighthouse, 2026-09-28). Below the window,
  // the footer's move is not a shift. The loaded panel keeps the same room:
  // late in the day a phone shows few slots, and the footer came up to
  // 762 px of an 839 px window (2026-11-03).
  if (loading) {
    return (
      <Box sx={{ minHeight: "100dvh" }}>
        <CircularProgress size={28} aria-label="Loading the schedule" />
      </Box>
    );
  }

  if (error || !state) {
    return (
      <Alert severity="error">{error ?? "The schedule is unavailable."}</Alert>
    );
  }

  return (
    <Stack spacing={3} sx={{ minHeight: "100dvh" }}>
      {stale ? (
        <Alert severity="warning">
          Could not refresh the schedule. Showing the last times I had, and
          trying again.
        </Alert>
      ) : null}
      {/* Above whichever of the two is showing. The host may open a queue the
          moment after somebody books, and the confirmation stays. */}
      {booking ? (
        <Alert
          ref={confirmation}
          severity="success"
          action={
            <Button
              color="inherit"
              size="small"
              onClick={() =>
                downloadIcs(buildIcs({ ...booking, hostName: state.hostName }))
              }
            >
              Add to calendar
            </Button>
          }
        >
          Booked for {formatDay(booking.startsAt)} at{" "}
          {formatTime(booking.startsAt)}. A calendar invite is on its way to{" "}
          {booking.email}. To cancel, decline the invite. To change the time,
          propose a new one from the invite.
          {booking.texted
            ? " A text confirmation is on its way to your phone."
            : null}
        </Alert>
      ) : null}
      {closedOnMe && mode === "slots" ? (
        <Alert severity="info">
          The queue closed before I reached you.
          {state.availableDates?.length ? " Pick a time below instead." : null}
        </Alert>
      ) : null}
      {state.mode === "unavailable" ? (
        <Alert severity="info">
          Online booking is still being set up. Email me and we will find a time
          the old fashioned way.
        </Alert>
      ) : state.mode === "queue" && state.queue ? (
        <QueuePanel
          queue={state.queue}
          place={place}
          joined={joined}
          onJoin={join}
          onLeave={leave}
          consentDisclosure={state.consentDisclosure}
        />
      ) : (
        <SlotList
          availableDates={state.availableDates ?? []}
          selectedDate={state.selectedDate}
          slots={state.slots}
          onSelectDate={selectDate}
          onBook={book}
          consentDisclosure={state.consentDisclosure}
        />
      )}

      {/* Only where there are times to qualify. Promising a time zone on a
          page showing no times reads as boilerplate. */}
      {state.mode === "unavailable" ? null : (
        <Typography variant="caption" sx={{ color: "text.disabled" }}>
          Times are shown in your own time zone ({viewerZone()}).
        </Typography>
      )}
    </Stack>
  );
}

/** Hands the browser a calendar file to save or open. */
function downloadIcs(ics: string) {
  const url = URL.createObjectURL(new Blob([ics], { type: "text/calendar" }));
  const anchor = document.createElement("a");
  anchor.href = url;
  anchor.download = "meeting-with-neb-abera.ics";
  anchor.click();
  setTimeout(() => URL.revokeObjectURL(url), 0);
}
