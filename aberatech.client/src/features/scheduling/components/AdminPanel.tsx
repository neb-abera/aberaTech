import Alert from "@mui/material/Alert";
import Box from "@mui/material/Box";
import Button from "@mui/material/Button";
import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
import Chip from "@mui/material/Chip";
import CircularProgress from "@mui/material/CircularProgress";
import Divider from "@mui/material/Divider";
import MenuItem from "@mui/material/MenuItem";
import Stack from "@mui/material/Stack";
import TextField from "@mui/material/TextField";
import Typography from "@mui/material/Typography";
import * as React from "react";
import SignInToSee from "../../progress/components/SignInToSee";
import { formatTime } from "../core/format";
import { type AdminMessage, messageTitle, stateChip } from "../core/messages";
import { useAdminQueue } from "../hooks/useAdminQueue";
import AvailabilityEditor from "./AvailabilityEditor";
import BookingLinksCard from "./BookingLinksCard";

/** What a calendar that cannot be read means for the host, and what to do. */
const calendarNotice = {
  refused:
    "Google no longer accepts this site's connection to your calendar, so times you are busy may be offered until you press Reconnect.",
  unreadable:
    "Your Google calendar cannot be read right now, so times you are busy may be offered: press Reconnect if this is still here in ten minutes.",
};

/**
 * The host's side of the queue: open it, work down the line, close it.
 *
 * This is the only screen in the feature that shows names and numbers, and it
 * is behind a Google sign-in restricted to one address.
 */
export default function AdminPanel() {
  const {
    configured,
    calendar,
    disconnectCalendar,
    signedIn,
    email,
    queue,
    messages,
    error,
    loading,
    openSession,
    closeSession,
    advance,
    setDuration,
  } = useAdminQueue();
  const [name, setName] = React.useState("");
  const [hoursOpen, setHoursOpen] = React.useState(8);
  const [openError, setOpenError] = React.useState<string | null>(null);

  if (loading) {
    return <CircularProgress size={28} aria-label="Loading" />;
  }

  if (!configured) {
    return (
      <Alert severity="info">
        Queue administration is not set up on this deployment yet. It needs
        Google credentials and an allowed address.
      </Alert>
    );
  }

  if (!signedIn) {
    return (
      <SignInToSee
        message="Sign in to run the queue."
        returnUrl="/schedule/admin"
      />
    );
  }

  const waiting =
    queue?.entries.filter((entry) => entry.state === "Waiting") ?? [];
  const serving = queue?.entries.find((entry) => entry.state === "Serving");

  return (
    <Stack spacing={3}>
      {error ? <Alert severity="error">{error}</Alert> : null}

      <Typography variant="caption" sx={{ color: "text.disabled" }}>
        Signed in as {email}
      </Typography>

      {calendar?.connected && calendar.problem ? (
        <Alert
          severity="warning"
          action={
            <Button
              size="small"
              color="inherit"
              href="/api/scheduling/admin/calendar/connect"
            >
              Reconnect
            </Button>
          }
        >
          {calendarNotice[calendar.problem]}
        </Alert>
      ) : null}

      <AvailabilityEditor enabled={signedIn} />

      <BookingLinksCard enabled={signedIn} />

      <Card variant="outlined">
        <CardContent>
          <Stack spacing={1.5}>
            <Typography variant="subtitle1" sx={{ fontWeight: 600 }}>
              Google calendar
            </Typography>

            {calendar?.connected ? (
              <>
                <Typography variant="body2" sx={{ color: "text.secondary" }}>
                  {calendar.problem
                    ? `Connected to ${calendar.email}, and not reading it now.`
                    : `Reading free/busy from ${calendar.email}. Times you are busy there are not offered here.`}
                </Typography>
                <Box>
                  <Button
                    size="small"
                    variant="outlined"
                    color="inherit"
                    onClick={() => void disconnectCalendar()}
                  >
                    Disconnect
                  </Button>
                </Box>
                <Typography variant="caption" sx={{ color: "text.disabled" }}>
                  Disconnecting removes the stored token from this site. It does
                  not withdraw the grant at Google — do that from your{" "}
                  <a
                    href="https://myaccount.google.com/permissions"
                    target="_blank"
                    rel="noopener noreferrer"
                    style={{ color: "inherit" }}
                  >
                    account permissions
                  </a>
                  .
                </Typography>
              </>
            ) : (
              <>
                <Typography variant="body2" sx={{ color: "text.secondary" }}>
                  Not connected. Slots are offered from your availability rules
                  alone, so anything already in your calendar can still be
                  booked over.
                </Typography>
                <Box>
                  <Button
                    size="small"
                    variant="contained"
                    href="/api/scheduling/admin/calendar/connect"
                  >
                    Connect Google calendar
                  </Button>
                </Box>
              </>
            )}
          </Stack>
        </CardContent>
      </Card>

      {queue?.open ? (
        <Card variant="outlined">
          <CardContent>
            <Stack spacing={2}>
              <Box
                sx={{
                  display: "flex",
                  alignItems: "center",
                  gap: 1.5,
                  flexWrap: "wrap",
                }}
              >
                <Typography variant="h6" component="p" sx={{ flexGrow: 1 }}>
                  {queue.name}
                </Typography>
                <Chip color="success" size="small" label="Open" />
                <Button
                  size="small"
                  color="inherit"
                  variant="outlined"
                  onClick={() => void closeSession()}
                >
                  Close the queue
                </Button>
              </Box>

              <Typography variant="body2" sx={{ color: "text.secondary" }}>
                {waiting.length} waiting
                {serving ? `, with ${serving.displayName} now` : ""}.
                {queue.closesAt
                  ? ` Open until ${formatTime(queue.closesAt)}, then it closes itself.`
                  : ""}
              </Typography>
            </Stack>
          </CardContent>
        </Card>
      ) : (
        <Card variant="outlined">
          <CardContent>
            <Stack
              spacing={2}
              component="form"
              onSubmit={async (event: React.FormEvent) => {
                event.preventDefault();
                setOpenError(await openSession(name.trim(), hoursOpen));
              }}
            >
              <Typography variant="h6" component="p">
                No queue is open
              </Typography>
              <Typography variant="body2" sx={{ color: "text.secondary" }}>
                Opening puts the queue on the public booking page immediately —
                there is nothing further to save. It stops taking names on its
                own after the time you pick, or when you close it.
              </Typography>
              {openError ? <Alert severity="error">{openError}</Alert> : null}
              <TextField
                label="What is this session?"
                placeholder="November initial counseling"
                value={name}
                onChange={(event) => setName(event.target.value)}
                required
                size="small"
                slotProps={{ htmlInput: { maxLength: 120 } }}
              />
              <TextField
                select
                size="small"
                label="Open for"
                value={hoursOpen}
                onChange={(event) => setHoursOpen(Number(event.target.value))}
                sx={{ width: 128 }}
              >
                {/* The same 1–24 range the server clamps to, so what is picked
                    here is what actually happens. */}
                {[1, 2, 3, 4, 6, 8, 12, 24].map((hours) => (
                  <MenuItem key={hours} value={hours}>
                    {hours === 1 ? "1 hour" : `${hours} hours`}
                  </MenuItem>
                ))}
              </TextField>
              <Box>
                <Button type="submit" variant="contained">
                  Open the queue
                </Button>
              </Box>
            </Stack>
          </CardContent>
        </Card>
      )}

      {queue && queue.entries.length > 0 ? (
        <Card variant="outlined">
          <CardContent>
            <Stack divider={<Divider />} spacing={1.5}>
              {queue.entries.map((entry) => (
                <Box
                  key={entry.id}
                  sx={{
                    display: "flex",
                    alignItems: "center",
                    gap: 1.5,
                    flexWrap: "wrap",
                    pt: 1,
                  }}
                >
                  <Chip size="small" label={entry.position} />
                  <Box sx={{ flexGrow: 1, minWidth: 180 }}>
                    <Typography variant="body1">{entry.displayName}</Typography>
                    <Typography
                      variant="caption"
                      sx={{ color: "text.secondary" }}
                    >
                      {entry.phoneE164}
                      {entry.projectedStart
                        ? ` · ${formatTime(entry.projectedStart)}`
                        : ""}
                    </Typography>
                  </Box>

                  {entry.state === "Waiting" || entry.state === "Serving" ? (
                    <TextField
                      select
                      size="small"
                      label="Needs"
                      value={entry.expectedMinutes}
                      onChange={(event) =>
                        void setDuration(entry.id, Number(event.target.value))
                      }
                      sx={{ width: 104 }}
                    >
                      {/* Bounded to the same range the server accepts. A queue
                          estimate feeds everybody behind, so this is a choice
                          from sensible lengths rather than a free number. */}
                      {[5, 10, 15, 20, 30, 45, 60, 90, 120].map((minutes) => (
                        <MenuItem key={minutes} value={minutes}>
                          {minutes} min
                        </MenuItem>
                      ))}
                    </TextField>
                  ) : null}

                  {entry.state === "Waiting" ? (
                    <>
                      <Button
                        size="small"
                        variant="contained"
                        onClick={() => void advance(entry.id, "start")}
                      >
                        Start
                      </Button>
                      <Button
                        size="small"
                        color="inherit"
                        onClick={() => void advance(entry.id, "no-show")}
                      >
                        No show
                      </Button>
                    </>
                  ) : entry.state === "Serving" ? (
                    <Button
                      size="small"
                      variant="contained"
                      onClick={() => void advance(entry.id, "done")}
                    >
                      Done
                    </Button>
                  ) : (
                    <Chip size="small" variant="outlined" label={entry.state} />
                  )}
                </Box>
              ))}
            </Stack>
          </CardContent>
        </Card>
      ) : null}

      <Card variant="outlined">
        <CardContent>
          <Stack spacing={1.5}>
            <Typography variant="subtitle1" sx={{ fontWeight: 600 }}>
              Messages
            </Typography>

            <Typography variant="body2" sx={{ color: "text.secondary" }}>
              Every text this site has decided to send: confirmations and
              reminders waiting for their moment, then what actually happened to
              each. A reminder listed here will go out even if this page is
              closed.
            </Typography>

            {messages &&
            (messages.upcoming.length > 0 || messages.recent.length > 0) ? (
              <Stack divider={<Divider />} spacing={1.5}>
                {messages.upcoming.map((message) => (
                  <MessageRow key={message.id} message={message} />
                ))}
                {messages.recent.map((message) => (
                  <MessageRow key={message.id} message={message} />
                ))}
              </Stack>
            ) : (
              <Typography variant="body2" sx={{ color: "text.disabled" }}>
                Nothing yet. Rows appear when somebody books or joins the queue.
              </Typography>
            )}
          </Stack>
        </CardContent>
      </Card>
    </Stack>
  );
}

/**
 * One outbound message: what it is, who it is for, and where it stands.
 *
 * Queued rows show when they are due; settled rows show when they went. The
 * only state allowed to shout is a dead letter, because a reminder that will
 * never arrive is the one thing on this page that needs a human.
 */
function MessageRow({ message }: { message: AdminMessage }) {
  const chip = stateChip(message.state, message.kind);
  const isQueued = message.state === "Pending" || message.state === "Failed";
  const when = isQueued
    ? message.dueAt
      ? `due ${formatTime(message.dueAt)}`
      : "due now"
    : message.sentAt
      ? formatTime(message.sentAt)
      : "";

  return (
    <Box
      sx={{
        display: "flex",
        alignItems: "center",
        gap: 1.5,
        flexWrap: "wrap",
        pt: 1,
      }}
    >
      <Box sx={{ flexGrow: 1, minWidth: 180 }}>
        <Typography variant="body2">{messageTitle(message)}</Typography>
        <Typography variant="caption" sx={{ color: "text.secondary" }}>
          {when}
          {message.attempts > 1 ? ` · attempt ${message.attempts}` : ""}
        </Typography>
        {message.lastError ? (
          <Typography
            variant="caption"
            sx={{ color: "error.main", display: "block" }}
          >
            {message.lastError}
          </Typography>
        ) : null}
      </Box>
      <Chip
        size="small"
        color={chip.color}
        variant={isQueued ? "outlined" : "filled"}
        label={chip.label}
      />
    </Box>
  );
}
