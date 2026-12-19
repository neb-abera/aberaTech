import Alert from "@mui/material/Alert";
import Button from "@mui/material/Button";
import CircularProgress from "@mui/material/CircularProgress";
import Link from "@mui/material/Link";
import Paper from "@mui/material/Paper";
import Stack from "@mui/material/Stack";
import Typography from "@mui/material/Typography";
import * as React from "react";
import SignInToSee from "../../progress/components/SignInToSee";
import { type Ask, type AsksView, age, clearAsk, fetchAsks } from "../core/api";

/** How often the list is read again, so an ask a session cleared leaves. */
const refreshEvery = 15000;

type View = { status: "loading" } | AsksView;

/**
 * Every open ask from every Claude session, one line each: the action, the
 * session with its link, and the machine. Done clears it at once.
 *
 * On 2026-12-19 about ten sessions on three machines asked the owner for
 * clicks and phone steps inside their own transcripts. This page is the one
 * place they all land. An ask a session cleared, or one past its expiry,
 * never shows.
 */
export default function AsksPanel() {
  const [view, setView] = React.useState<View>({ status: "loading" });
  const [now, setNow] = React.useState(() => Date.now());
  const [problem, setProblem] = React.useState<string | null>(null);
  const done = React.useRef(new Set<string>());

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
      {view.asks.length === 0 ? (
        <Typography color="text.secondary">No session needs you.</Typography>
      ) : (
        <Stack
          spacing={1.5}
          component="ul"
          sx={{ listStyle: "none", p: 0, m: 0 }}
        >
          {view.asks.map((ask) => (
            <Paper
              key={ask.id}
              component="li"
              variant="outlined"
              sx={{ p: 2, display: "flex", gap: 2, alignItems: "center" }}
            >
              <Stack spacing={0.5} sx={{ flex: 1, minWidth: 0 }}>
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
              </Stack>
              <Button variant="outlined" onClick={() => void markDone(ask)}>
                Done
              </Button>
            </Paper>
          ))}
        </Stack>
      )}
    </Stack>
  );
}
