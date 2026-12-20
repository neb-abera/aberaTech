import Alert from "@mui/material/Alert";
import Button from "@mui/material/Button";
import Chip from "@mui/material/Chip";
import CircularProgress from "@mui/material/CircularProgress";
import Dialog from "@mui/material/Dialog";
import DialogContent from "@mui/material/DialogContent";
import DialogTitle from "@mui/material/DialogTitle";
import Link from "@mui/material/Link";
import Paper from "@mui/material/Paper";
import Stack from "@mui/material/Stack";
import TextField from "@mui/material/TextField";
import Typography from "@mui/material/Typography";
import * as React from "react";
import SignInToSee from "../../progress/components/SignInToSee";
import {
  type Ask,
  type AsksView,
  age,
  clearAsk,
  clock,
  delayAsk,
  delayChoices,
  fetchAsks,
  seeAsk,
  skipAsk,
} from "../core/api";

/** How often the list is read again, so an ask a session cleared leaves. */
const refreshEvery = 15000;

type View = { status: "loading" } | AsksView;

/**
 * Every open ask from every Claude session, one card each: the action, the
 * session with its link, and the machine, then the alarm app's options as
 * four one-tap buttons. Done clears it. Delay picks a time and alerts once
 * more then. Seen keeps it listed for a day with no more alerts. Skip closes
 * it at once and offers a reason for the session.
 *
 * On 2026-12-19 about ten sessions on three machines asked the owner for
 * clicks and phone steps inside their own transcripts. This page is the one
 * place they all land. An ask a session cleared, or one past its expiry,
 * never shows. On 2026-12-20 he was at a movie and wanted to say "seen,
 * later" without Done. He chose these four buttons that day.
 */
export default function AsksPanel() {
  const [view, setView] = React.useState<View>({ status: "loading" });
  const [now, setNow] = React.useState(() => Date.now());
  const [problem, setProblem] = React.useState<string | null>(null);
  const done = React.useRef(new Set<string>());
  const [delaying, setDelaying] = React.useState<Ask | null>(null);
  const [skipped, setSkipped] = React.useState<Ask | null>(null);

  const refresh = React.useCallback(async (signal?: AbortSignal) => {
    const next = await fetchAsks(signal);
    if (signal?.aborted) return;
    setNow(Date.now());
    if (next.status === "owner") {
      setView({
        status: "owner",
        asks: next.asks.filter((ask) => !done.current.has(ask.id)),
      });
    } else {
      setView((current) =>
        next.status === "error" && current.status === "owner" ? current : next,
      );
    }
  }, []);

  React.useEffect(() => {
    const controller = new AbortController();
    void refresh(controller.signal);
    const timer = setInterval(
      () => void refresh(controller.signal),
      refreshEvery,
    );
    return () => {
      controller.abort();
      clearInterval(timer);
    };
  }, [refresh]);

  const markDone = async (ask: Ask) => {
    done.current.add(ask.id);
    setProblem(null);
    setView((current) =>
      current.status === "owner"
        ? { ...current, asks: current.asks.filter((a) => a.id !== ask.id) }
        : current,
    );
    if (!(await clearAsk(ask.id))) {
      done.current.delete(ask.id);
      setProblem(`"${ask.action}" was not cleared. Try again.`);
      void refresh();
    }
  };

  /** Applies a change on screen at once, then on the server. */
  const update = (ask: Ask, change: Partial<Ask>) =>
    setView((current) =>
      current.status === "owner"
        ? {
            ...current,
            asks: current.asks.map((a) =>
              a.id === ask.id ? { ...a, ...change } : a,
            ),
          }
        : current,
    );

  const markSeen = async (ask: Ask) => {
    setProblem(null);
    update(ask, { state: "seen", seenAt: new Date().toISOString() });
    if (!(await seeAsk(ask.id))) {
      setProblem(`"${ask.action}" was not marked seen. Try again.`);
      void refresh();
    }
  };

  const markDelayed = async (ask: Ask, until: Date) => {
    setDelaying(null);
    setProblem(null);
    update(ask, { state: "delayed", delayedUntil: until.toISOString() });
    if (!(await delayAsk(ask.id, until))) {
      setProblem(`"${ask.action}" was not delayed. Try again.`);
      void refresh();
    }
  };

  const markSkipped = async (ask: Ask) => {
    done.current.add(ask.id);
    setProblem(null);
    setSkipped(ask);
    setView((current) =>
      current.status === "owner"
        ? { ...current, asks: current.asks.filter((a) => a.id !== ask.id) }
        : current,
    );
    if (!(await skipAsk(ask.id))) {
      done.current.delete(ask.id);
      setSkipped(null);
      setProblem(`"${ask.action}" was not skipped. Try again.`);
      void refresh();
    }
  };

  if (view.status === "loading") {
    return <CircularProgress size={28} aria-label="Loading" />;
  }

  if (view.status === "visitor") {
    return (
      <SignInToSee
        message="This page is the owner's. Sign in to see it."
        returnUrl="/asks"
      />
    );
  }

  if (view.status === "error") {
    return <Alert severity="error">The asks could not be read.</Alert>;
  }

  return (
    <Stack spacing={2}>
      {problem && <Alert severity="error">{problem}</Alert>}
      {skipped && <SkipReason ask={skipped} onClose={() => setSkipped(null)} />}
      <DelaySheet
        ask={delaying}
        onClose={() => setDelaying(null)}
        onPick={(ask, until) => void markDelayed(ask, until)}
      />
      {view.asks.length === 0 ? (
        <Typography color="text.secondary">No session needs you.</Typography>
      ) : (
        <Stack
          spacing={1.5}
          component="ul"
          sx={{ listStyle: "none", p: 0, m: 0 }}
        >
          {view.asks.map((ask) => (
            <Paper key={ask.id} component="li" variant="outlined" sx={{ p: 2 }}>
              <Stack spacing={0.5} sx={{ minWidth: 0 }}>
                <Typography variant="body1" sx={{ fontWeight: 600 }}>
                  {ask.action}
                </Typography>
                <Typography variant="body2" color="text.secondary">
                  {ask.link ? (
                    <Link href={ask.link} rel="noopener noreferrer">
                      {ask.session}
                    </Link>
                  ) : (
                    ask.session
                  )}
                  {` · ${ask.machine} · ${age(ask.createdAt, now)}`}
                </Typography>
                {ask.state === "seen" && ask.seenAt && (
                  <Chip
                    size="small"
                    sx={{ alignSelf: "flex-start" }}
                    label={`Seen ${clock(ask.seenAt)}`}
                  />
                )}
                {ask.state === "delayed" && ask.delayedUntil && (
                  <Chip
                    size="small"
                    color="primary"
                    variant="outlined"
                    sx={{ alignSelf: "flex-start" }}
                    label={`Delayed to ${clock(ask.delayedUntil)}`}
                  />
                )}
              </Stack>
              <Stack
                direction="row"
                useFlexGap
                spacing={1}
                sx={{
                  mt: 1.5,
                  flexWrap: "wrap",
                  "& > *": { flex: "1 1 0", minWidth: "fit-content" },
                }}
              >
                <Button variant="contained" onClick={() => void markDone(ask)}>
                  Done
                </Button>
                <Button variant="outlined" onClick={() => setDelaying(ask)}>
                  Delay
                </Button>
                {ask.state !== "seen" && (
                  <Button variant="outlined" onClick={() => void markSeen(ask)}>
                    Seen
                  </Button>
                )}
                <Button
                  variant="outlined"
                  color="inherit"
                  onClick={() => void markSkipped(ask)}
                >
                  Skip
                </Button>
              </Stack>
            </Paper>
          ))}
        </Stack>
      )}
    </Stack>
  );
}

/**
 * The Delay sheet: Reminders' choices with their exact times, then the
 * alarm app's "Delay by" field in hours for anything else.
 */
function DelaySheet({
  ask,
  onClose,
  onPick,
}: {
  ask: Ask | null;
  onClose: () => void;
  onPick: (ask: Ask, until: Date) => void;
}) {
  const [hours, setHours] = React.useState("");
  const [picking, setPicking] = React.useState(false);
  React.useEffect(() => {
    setHours("");
    setPicking(false);
  }, [ask]);
  if (!ask) return null;
  const value = Number(hours);
  const valid =
    hours.trim() !== "" && Number.isFinite(value) && value > 0 && value <= 24;
  return (
    <Dialog open onClose={onClose} fullWidth maxWidth="xs">
      <DialogTitle>Delay this ask</DialogTitle>
      <DialogContent>
        <Stack spacing={1}>
          {delayChoices(new Date()).map((choice) => (
            <Button
              key={choice.label}
              variant="outlined"
              onClick={() => onPick(ask, choice.until)}
              sx={{ justifyContent: "space-between" }}
            >
              <span>{choice.label}</span>
              <span>{clock(choice.until)}</span>
            </Button>
          ))}
          {picking ? (
            <Stack
              direction="row"
              spacing={1}
              sx={{ alignItems: "flex-start" }}
            >
              <TextField
                autoFocus
                label="Delay by"
                value={hours}
                onChange={(e) => setHours(e.target.value)}
                slotProps={{
                  htmlInput: { inputMode: "decimal" },
                  input: { endAdornment: "h" },
                }}
                error={hours.trim() !== "" && !valid}
                helperText={hours.trim() !== "" && !valid ? "0.1 to 24 h" : " "}
                sx={{ flex: 1 }}
              />
              <Button
                variant="contained"
                disabled={!valid}
                onClick={() =>
                  onPick(ask, new Date(Date.now() + value * 3600000))
                }
                sx={{ mt: 1 }}
              >
                Delay
              </Button>
            </Stack>
          ) : (
            <Button variant="outlined" onClick={() => setPicking(true)}>
              Pick a time
            </Button>
          )}
        </Stack>
      </DialogContent>
    </Dialog>
  );
}

/** After a one-tap Skip: an optional reason the session reads. */
function SkipReason({ ask, onClose }: { ask: Ask; onClose: () => void }) {
  const [reason, setReason] = React.useState("");
  const [state, setState] = React.useState<"typing" | "sending" | "failed">(
    "typing",
  );
  const send = async () => {
    setState("sending");
    if (await skipAsk(ask.id, reason)) onClose();
    else setState("failed");
  };
  return (
    <Paper variant="outlined" sx={{ p: 2 }}>
      <Stack spacing={1}>
        <Stack direction="row" spacing={1} sx={{ alignItems: "flex-start" }}>
          <Typography sx={{ flex: 1, minWidth: 0 }}>
            <strong>Skipped:</strong> {ask.action}
          </Typography>
          <Button size="small" color="inherit" onClick={onClose}>
            Close
          </Button>
        </Stack>
        <Stack
          direction={{ xs: "column", sm: "row" }}
          spacing={1}
          sx={{ alignItems: { xs: "stretch", sm: "flex-start" } }}
        >
          <TextField
            size="small"
            multiline
            maxRows={4}
            placeholder="Reason for the session (optional)"
            slotProps={{
              htmlInput: { "aria-label": "Reason for the session (optional)" },
            }}
            value={reason}
            onChange={(e) => setReason(e.target.value.slice(0, 200))}
            error={state === "failed"}
            helperText={state === "failed" ? "Not sent. Try again." : undefined}
            sx={{ flex: 1 }}
          />
          <Button
            variant="contained"
            disabled={reason.trim() === "" || state === "sending"}
            onClick={() => void send()}
          >
            Send
          </Button>
        </Stack>
      </Stack>
    </Paper>
  );
}
