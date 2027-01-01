import Alert from "@mui/material/Alert";
import AlertTitle from "@mui/material/AlertTitle";
import Box from "@mui/material/Box";
import Button from "@mui/material/Button";
import Chip from "@mui/material/Chip";
import CircularProgress from "@mui/material/CircularProgress";
import Stack from "@mui/material/Stack";
import Typography from "@mui/material/Typography";
import * as React from "react";
import SignInToSee from "../../progress/components/SignInToSee";
import {
  type AcknowledgedVia,
  type ActionResult,
  type AlertItem,
  type AlertsState,
  type AlertsView,
  type AlertType,
  fetchAlerts,
  formatClock,
  formatWhen,
  isUnreachable,
  muteAlerts,
  sendEventTest,
  sendTestAlert,
  sendTestNotification,
  setEventType,
  skipAlert,
  unmuteAlerts,
  unskipAlert,
} from "../core/api";
import { ringPollMs } from "../core/ring";
import { unchosenType } from "../core/rules";
import { alarmLine, count, describe, typeLabels } from "../core/settings";
import AlertSettingsForm from "./AlertSettingsForm";
import { DeleteEventDialog, EditEventDialog } from "./EventDialogs";
import HowEventsAlert from "./HowEventsAlert";
import NewEventForm from "./NewEventForm";
import PhonesSection, { type PhonesApi, phonesApi } from "./PhonesSection";
import RingInBrowser from "./RingInBrowser";
import RoutinesSection, {
  type RoutinesApi,
  routinesApi,
} from "./RoutinesSection";
import RulesSection, { type RulesApi, rulesApi } from "./RulesSection";
import SyncNote from "./SyncNote";
import {
  type Pending,
  type SendOutcome,
  type SyncStatus,
  usePendingChanges,
} from "./usePendingChanges";

/** The status sends the phone up to 100 events for its day view. The page lists the first 25. */
const listedOnPage = 25;

/** How often the page asks again on its own. Every 15 s while it rings in this browser. */
const refreshEvery = 60_000;

type View = { status: "loading" } | AlertsView;

type MuteChoice = "hour" | "morning" | "off";
type TypeChoice = AlertType | "default";

/** The most pressing of an item's changes: waiting, then sending, then saved. */
function mostPressing(
  ...changes: (Pending<unknown> | undefined)[]
): SyncStatus | undefined {
  const order: SyncStatus[] = ["waiting", "sending", "saved"];
  return order.find((status) =>
    changes.some((change) => change?.status === status),
  );
}

/** The type the server gives an event once its choice is dropped: #critical, then a rule, then the default. */
function defaultTypeOf(alert: AlertItem, state: AlertsState) {
  return unchosenType(alert, state.rules ?? [], state.settings.defaultType);
}

/**
 * The owner's calendar alerts: whether they are on, the next ones, and the
 * buttons. Plain requests and a timer, so it works from a work computer
 * that blocks everything else.
 */
export default function AlertsPanel({
  phones = phonesApi,
  routines = routinesApi,
  rules = rulesApi,
}: {
  phones?: PhonesApi;
  routines?: RoutinesApi;
  rules?: RulesApi;
} = {}) {
  const [view, setView] = React.useState<View>({ status: "loading" });
  const [ringing, setRinging] = React.useState(false);
  const [busy, setBusy] = React.useState(false);
  const [problem, setProblem] = React.useState<string | null>(null);
  const [notice, setNotice] = React.useState<string | null>(null);
  const [calendarWrite, setCalendarWrite] = React.useState<string | null>(null);
  const [editing, setEditing] = React.useState<AlertItem | null>(null);
  const [deleting, setDeleting] = React.useState<AlertItem | null>(null);
  const alive = React.useRef(true);

  // Counts the states a press or a form has put on the page.
  const stateFrom = React.useRef(0);
  const show = React.useCallback((state: AlertsState) => {
    stateFrom.current += 1;
    setView({ status: "owner", state });
  }, []);

  const refresh = React.useCallback(async () => {
    for (;;) {
      const before = stateFrom.current;
      const next = await fetchAlerts();
      if (!alive.current) return;
      // A press was answered while this read was out. The read may have
      // been written before that change, so it is dropped and asked again.
      if (stateFrom.current !== before) continue;
      // A refresh with no answer keeps the page as it was, so the controls
      // and their waiting changes stay in view.
      setView((current) =>
        next.status === "error" && current.status === "owner" ? current : next,
      );
      return;
    }
  }, []);

  React.useEffect(() => {
    alive.current = true;
    let timer = 0;
    const tick = async () => {
      await refresh();
      if (alive.current)
        timer = window.setTimeout(tick, ringing ? ringPollMs : refreshEvery);
    };
    void tick();
    return () => {
      alive.current = false;
      window.clearTimeout(timer);
    };
  }, [refresh, ringing]);

  // Presses are numbered in the order they are made. Their answers can
  // come back in another order.
  const pressed = React.useRef(0);
  const messageFrom = React.useRef(0);
  const inFlight = React.useRef(0);
  const overlapped = React.useRef(false);

  /**
   * Sends one press and applies its answer. Two rules cover answers that
   * come back out of order. A message never replaces the message of a
   * newer press. After two presses were out together, the state is read
   * again once both have answered, because either answer may have been
   * written before the other's change.
   */
  const answer = async (
    press: () => Promise<ActionResult>,
    done: () => string,
  ): Promise<ActionResult | null> => {
    pressed.current += 1;
    const mine = pressed.current;
    if (inFlight.current > 0) overlapped.current = true;
    inFlight.current += 1;
    let result: ActionResult;
    try {
      result = await press();
    } finally {
      inFlight.current -= 1;
    }
    if (!alive.current) return null;
    if (result.ok) {
      const state = result.state;
      if (state) {
        show(state);
        setCalendarWrite(state.calendarWrite ?? null);
      }
      if (mine > messageFrom.current) {
        messageFrom.current = mine;
        setNotice(done());
      }
    }
    if (overlapped.current && inFlight.current === 0) {
      overlapped.current = false;
      void refresh();
    }
    return result;
  };

  const act = async (
    press: () => Promise<ActionResult>,
    done: () => string,
  ) => {
    setBusy(true);
    setProblem(null);
    setNotice(null);
    const result = await answer(press, done);
    if (!result) return;
    setBusy(false);
    if (!result.ok) setProblem(explain(result));
  };

  /**
   * Sends a change the page already shows. The answer's state replaces the
   * page's, and the done message says what the server stored.
   */
  const confirm = async (
    press: () => Promise<ActionResult>,
    done: () => string,
  ): Promise<SendOutcome> => {
    const result = await answer(press, done);
    if (!result || result.ok) return { ok: true };
    if (isUnreachable(result)) return { ok: false, offline: true };
    return { ok: false, offline: false, problem: explain(result) };
  };
  const refused = (_key: string, reason: string) => {
    if (alive.current) setProblem(reason);
  };
  const titleOf = (key: string) =>
    view.status === "owner"
      ? (view.state.alerts.find((alert) => alert.key === key)?.title ??
        "The event")
      : "The event";

  const mutes = usePendingChanges<MuteChoice>(
    (_key, until) =>
      confirm(
        () => (until === "off" ? unmuteAlerts() : muteAlerts(until)),
        () =>
          until === "off"
            ? "Alerts are on again."
            : "Muted. Alerts due before then are not sent.",
      ),
    refused,
  );
  const skips = usePendingChanges<boolean>(
    (key, skipped) =>
      confirm(
        () => (skipped ? skipAlert(key) : unskipAlert(key)),
        () =>
          skipped
            ? `${titleOf(key)} will not alert.`
            : `${titleOf(key)} will alert again.`,
      ),
    refused,
  );
  const types = usePendingChanges<TypeChoice>(
    (key, type) =>
      confirm(
        () => setEventType(key, type),
        () =>
          type === "default"
            ? `${titleOf(key)} follows the calendar and the default again.`
            : `${titleOf(key)} is set to ${typeLabels[type]}, every occurrence.`,
      ),
    refused,
  );
  const press = () => {
    setProblem(null);
    setNotice(null);
  };

  if (view.status === "loading") {
    return <CircularProgress size={28} aria-label="Loading" />;
  }

  if (view.status === "visitor") {
    return (
      <SignInToSee
        message="This page is the owner's. Sign in to see it."
        returnUrl="/alerts"
      />
    );
  }

  if (view.status === "unconfigured") {
    return <Unconfigured missing={view.missing} />;
  }

  if (view.status === "error") {
    return (
      <Stack spacing={2} sx={{ alignItems: "flex-start" }}>
        <Alert severity="error">The server did not answer.</Alert>
        <Button variant="outlined" onClick={() => void refresh()}>
          Refresh
        </Button>
      </Stack>
    );
  }

  const { state } = view;
  const when = (iso: string) => formatWhen(iso, state.timeZone);
  // A mute pressed and not yet confirmed shows at once. Until the server
  // answers, the page does not know the end, so the chip says Muted.
  const muteChange = mutes.pending.mute;
  const muteUnconfirmed =
    muteChange && muteChange.status !== "saved" ? muteChange.value : undefined;
  const muted =
    muteUnconfirmed !== undefined
      ? muteUnconfirmed !== "off"
      : state.mutedUntil !== null;
  /** The alert as the page shows it: a type or a skip pressed and not yet confirmed wins. */
  const shown = (alert: AlertItem): AlertItem => {
    const type = types.pending[alert.key]?.value;
    const skipped = skips.pending[alert.key]?.value;
    return {
      ...alert,
      ...(type === undefined
        ? {}
        : type === "default"
          ? defaultTypeOf(alert, state)
          : { type, typeFrom: "set" }),
      ...(skipped === undefined ? {} : { skipped }),
    };
  };
  const written = (next: AlertsState, message: string) => {
    if (!alive.current) return;
    setEditing(null);
    setDeleting(null);
    setProblem(null);
    show(next);
    setNotice(message);
  };

  return (
    <Stack spacing={3}>
      <ReadFailed state={state} when={when} />
      <Stack
        direction="row"
        spacing={1}
        useFlexGap
        sx={{ alignItems: "center", flexWrap: "wrap" }}
      >
        <Chip
          label={
            !muted
              ? "Active"
              : muteUnconfirmed === undefined && state.mutedUntil
                ? `Muted until ${when(state.mutedUntil)}`
                : "Muted"
          }
          color={muted ? "warning" : "success"}
          aria-label={`Alert state: ${muted ? "muted" : "active"}`}
        />
        <Button
          variant="outlined"
          onClick={() => {
            press();
            mutes.change("mute", "hour");
          }}
        >
          Mute 1 hour
        </Button>
        <Button
          variant="outlined"
          onClick={() => {
            press();
            mutes.change("mute", "morning");
          }}
        >
          Mute until tomorrow 06:00
        </Button>
        <Button
          variant="outlined"
          disabled={!muted}
          onClick={() => {
            press();
            mutes.change("mute", "off");
          }}
        >
          Unmute
        </Button>
        <Button
          variant="contained"
          disabled={busy}
          onClick={() =>
            void act(
              sendTestAlert,
              () =>
                `Ring until stopped test sent. It ${alarmLine(state.settings, state.bounds.maxEmergencySounds)}`,
            )
          }
        >
          Test: ring until stopped
        </Button>
        <Button
          variant="outlined"
          disabled={busy}
          onClick={() =>
            void act(
              sendTestNotification,
              () => "Ring once test sent. Check the phone for one sound.",
            )
          }
        >
          Test: ring once
        </Button>
        <Button variant="text" size="small" onClick={() => void refresh()}>
          Refresh
        </Button>
        <SyncNote status={muteChange?.status} />
      </Stack>

      {problem && (
        <Alert severity="warning" onClose={() => setProblem(null)}>
          {problem}
        </Alert>
      )}
      {notice && (
        <Alert severity="info" onClose={() => setNotice(null)}>
          {notice}
        </Alert>
      )}
      {calendarWrite && (
        <Alert severity="warning" onClose={() => setCalendarWrite(null)}>
          <AlertTitle>Google Calendar was not changed</AlertTitle>
          {calendarWrite} The choice is saved here and alerts follow it.
        </Alert>
      )}

      <RingInBrowser
        state={state}
        onState={(next) => {
          if (alive.current) show(next);
        }}
        onEnabledChange={setRinging}
      />

      <Calendar state={state} when={when} />

      <Box>
        <Typography variant="h2" sx={{ fontSize: "1.25rem", mb: 1 }}>
          Next alerts
        </Typography>
        <Typography variant="body2" sx={{ color: "text.secondary", mb: 1 }}>
          Each type holds for every occurrence of the event. Ring until stopped
          also adds #critical to the event in Google Calendar. Off and Ring once
          remove it. Edit and Delete change the event in Google Calendar.
        </Typography>
        {state.alerts.length === 0 ? (
          <Typography variant="body1" sx={{ color: "text.secondary" }}>
            No alerts coming up.
          </Typography>
        ) : (
          <Stack
            component="ul"
            aria-label="Next alerts"
            spacing={1.5}
            sx={{ listStyle: "none", p: 0, m: 0 }}
          >
            {state.alerts.slice(0, listedOnPage).map((stored) => {
              const alert = shown(stored);
              return (
                <Item
                  key={alert.key}
                  alert={alert}
                  when={when}
                  clock={(iso) => formatClock(iso, state.timeZone)}
                  defaultLead={state.defaultLeadMinutes}
                  busy={busy}
                  sync={mostPressing(
                    types.pending[alert.key],
                    skips.pending[alert.key],
                  )}
                  onSkip={() => {
                    press();
                    skips.change(alert.key, true);
                  }}
                  onUndo={() => {
                    press();
                    skips.change(alert.key, false);
                  }}
                  onTest={() =>
                    void act(
                      () => sendEventTest(alert.key),
                      () =>
                        `Test of ${alert.title} sent, titled "Test: ${alert.title}", set to ${typeLabels[alert.type].toLowerCase()}.`,
                    )
                  }
                  onType={(type) => {
                    press();
                    types.change(alert.key, type);
                  }}
                  onEdit={() => setEditing(stored)}
                  onDelete={() => setDeleting(stored)}
                />
              );
            })}
          </Stack>
        )}
      </Box>

      {editing && (
        <EditEventDialog
          alert={editing}
          when={when}
          onClose={() => setEditing(null)}
          onSaved={written}
        />
      )}
      {deleting && (
        <DeleteEventDialog
          alert={deleting}
          when={when}
          onClose={() => setDeleting(null)}
          onDeleted={written}
        />
      )}

      <NewEventForm
        defaultLead={state.defaultLeadMinutes}
        onCreated={(created) => {
          if (alive.current) show(created);
        }}
      />

      {/* Under the next alerts and the new event form: the alarms that ring
          next are read in one place (Neb, 2026-10-02). */}
      <RoutinesSection
        routines={state.routines ?? []}
        api={routines}
        onState={(next) => {
          if (alive.current) show(next);
        }}
      />

      <RulesSection
        rules={state.rules ?? []}
        api={rules}
        onState={(next) => {
          if (alive.current) show(next);
        }}
      />

      <HowEventsAlert
        settings={state.settings}
        maxSounds={state.bounds.maxEmergencySounds}
      />

      <Typography variant="body2" sx={{ color: "text.secondary" }}>
        {describe(
          state.settings,
          state.bounds.maxEmergencySounds,
          state.timeZone,
        )}
      </Typography>

      <PhonesSection
        api={phones}
        when={when}
        pushMissing={state.push?.missing ?? []}
      />

      <AlertSettingsForm
        settings={state.settings}
        bounds={state.bounds}
        onSaved={(saved) => {
          if (alive.current) show(saved);
        }}
      />
    </Stack>
  );
}

function explain(result: Exclude<ActionResult, { ok: true }>): string {
  switch (result.reason) {
    case "throttled":
      return "Too many presses. Wait a minute.";
    case "visitor":
      return "The session expired. Reload and sign in again.";
    case "pushover":
      return `Pushover refused the test: ${result.detail ?? "no reason given"}.`;
    case "refused":
      return "The server refused. Refresh and try again.";
    default:
      return "No answer from the server. Check the connection and try again.";
  }
}

/**
 * A calendar that cannot be read, first on the page. Every alert listed
 * comes from the last read that worked, and the owner has to know that.
 */
function ReadFailed({
  state,
  when,
}: {
  state: AlertsState;
  when: (iso: string) => string;
}) {
  if (!state.lastFetchError || !state.lastFetchAt) return null;
  return (
    <Alert severity="error">
      <AlertTitle>The calendar cannot be read</AlertTitle>
      The last read, {when(state.lastFetchAt)}, failed:{" "}
      {state.lastFetchError.replace(/\.$/, "")}.
      {state.lastFetchError === "HTTP 404"
        ? " Google answers 404 when the secret address is wrong or was reset."
        : ""}{" "}
      {state.lastSuccessAt
        ? `The last good read was ${when(state.lastSuccessAt)}. The alerts below are from that read.`
        : "No read has worked since the server started, so no alerts are planned."}
    </Alert>
  );
}

function Calendar({
  state,
  when,
}: {
  state: AlertsState;
  when: (iso: string) => string;
}) {
  return (
    <Stack spacing={1}>
      <Typography variant="body1">
        {state.lastSuccessAt !== null
          ? `Calendar read ${when(state.lastSuccessAt)}, every ${state.pollMinutes} minutes.`
          : state.lastFetchAt === null
            ? "Calendar not read yet. The first read is within a minute of the server starting."
            : `No read of the calendar has worked yet. It is tried every ${state.pollMinutes} minutes.`}
      </Typography>
      {state.lastSend && (
        <Typography variant="body2" sx={{ color: "text.secondary" }}>
          Last send: {state.lastSend.title}, {when(state.lastSend.at)},{" "}
          {state.lastSend.outcome}.
        </Typography>
      )}
    </Stack>
  );
}

/** Where an alert's type came from, and which settings it sends with. */
/** "on phone", "in a browser", "in Pushover": where an alarm was answered. */
function acknowledgedWhere(via: AcknowledgedVia | null): string {
  if (via === "phone") return "on phone";
  if (via === "pushover") return "in Pushover";
  return "in a browser";
}

function typeLine(alert: AlertItem): string {
  const from =
    alert.typeFrom === "set"
      ? "set here"
      : alert.typeFrom === "critical"
        ? "from #critical in the calendar"
        : alert.typeFrom === "rule"
          ? "from a rule under Rules"
          : "the default for unmarked events";
  if (alert.type === "none")
    return `Sends nothing: ${from}. Send test is off until you choose Ring once or Ring until stopped.`;
  return `${typeLabels[alert.type]}: ${from}. The ${typeLabels[alert.type]} settings apply.`;
}

function Item({
  alert,
  when,
  clock,
  defaultLead,
  busy,
  sync,
  onSkip,
  onUndo,
  onTest,
  onType,
  onEdit,
  onDelete,
}: {
  alert: AlertItem;
  when: (iso: string) => string;
  clock: (iso: string) => string;
  defaultLead: number;
  busy: boolean;
  /** Where this item's last type or skip change stands with the server. */
  sync?: SyncStatus;
  onSkip: () => void;
  onUndo: () => void;
  onTest: () => void;
  onType: (type: AlertType | "default") => void;
  onEdit: () => void;
  onDelete: () => void;
}) {
  const at = `${alert.title} at ${when(alert.startsAt)}`;
  return (
    <Box
      component="li"
      sx={{
        border: 1,
        borderColor: "divider",
        borderRadius: 1,
        p: 1.5,
        display: "flex",
        gap: 1,
        alignItems: "center",
        flexWrap: "wrap",
      }}
    >
      <Box sx={{ flex: "1 1 16rem", minWidth: 0 }}>
        <Typography variant="body1" sx={{ fontWeight: 600 }}>
          {alert.title}
        </Typography>
        <Typography variant="body2">
          Alert {when(alert.alertAt)}, starts {when(alert.startsAt)}.
        </Typography>
        {alert.location && (
          <Typography variant="body2" sx={{ color: "text.secondary" }}>
            {alert.location}
          </Typography>
        )}
        <Typography variant="body2" sx={{ color: "text.secondary" }}>
          {alert.source === "reminder"
            ? "Time from the event's notification."
            : `No notification in the feed: ${count(defaultLead, "minute")} before, the default lead.`}
        </Typography>
        <Typography variant="body2" sx={{ color: "text.secondary" }}>
          {typeLine(alert)}
        </Typography>
        {alert.acknowledged && alert.acknowledgedAt && (
          <Typography variant="body2" sx={{ fontWeight: 600 }}>
            Acknowledged {acknowledgedWhere(alert.acknowledgedVia)} at{" "}
            {clock(alert.acknowledgedAt)}
          </Typography>
        )}
        <Stack
          direction="row"
          spacing={1}
          useFlexGap
          role="group"
          aria-label={`Type of ${at}`}
          sx={{ mt: 1, alignItems: "center", flexWrap: "wrap" }}
        >
          {(["none", "notification", "alarm"] as const).map((type) => (
            <Chip
              key={type}
              size="small"
              label={typeLabels[type]}
              aria-label={`Set ${at} to ${typeLabels[type]}`}
              aria-pressed={alert.type === type}
              color={alert.type === type ? "primary" : "default"}
              variant={alert.type === type ? "filled" : "outlined"}
              onClick={() => onType(type)}
            />
          ))}
          {alert.typeFrom === "set" && (
            <Button
              size="small"
              onClick={() => onType("default")}
              aria-label={`Use the default type for ${at}`}
            >
              Use default
            </Button>
          )}
        </Stack>
        <SyncNote status={sync} />
      </Box>
      {alert.critical && <Chip size="small" color="error" label="Critical" />}
      {alert.skipped && <Chip size="small" label="Skipped" />}
      {alert.muted && !alert.skipped && (
        <Chip size="small" color="warning" label="Muted" />
      )}
      <Button
        size="small"
        variant="outlined"
        disabled={busy || alert.type === "none"}
        onClick={onTest}
        aria-label={`Send test of ${at}`}
      >
        Send test
      </Button>
      {alert.skipped ? (
        <Button size="small" onClick={onUndo} aria-label={`Undo skip of ${at}`}>
          Undo skip
        </Button>
      ) : (
        <Button
          size="small"
          variant="outlined"
          onClick={onSkip}
          aria-label={`Skip ${at}`}
        >
          Skip
        </Button>
      )}
      <Button
        size="small"
        variant="outlined"
        disabled={busy}
        onClick={onEdit}
        aria-label={`Edit ${at}`}
      >
        Edit
      </Button>
      <Button
        size="small"
        variant="outlined"
        color="error"
        disabled={busy}
        onClick={onDelete}
        aria-label={`Delete ${at}`}
      >
        Delete
      </Button>
    </Box>
  );
}

function Unconfigured({ missing }: { missing: string[] }) {
  if (missing.length === 0) {
    return (
      <Alert severity="info">
        Alerts are off on this deployment: it has no owner sign-in.
      </Alert>
    );
  }

  return (
    <Stack spacing={2}>
      <Alert severity="info">
        Alerts are off. This deployment is missing these settings:
        <Box
          component="ul"
          aria-label="Missing settings"
          sx={{ mt: 1, mb: 0, pl: 3 }}
        >
          {missing.map((name) => (
            <li key={name}>
              <code>{name}</code>
            </li>
          ))}
        </Box>
      </Alert>
      <Typography variant="body1">To switch them on:</Typography>
      <Box
        component="ol"
        aria-label="Steps to switch on"
        sx={{ m: 0, pl: 3, "& li": { mb: 1 } }}
      >
        <li>
          In Google Calendar, open Settings, pick the calendar, then Integrate
          calendar. Copy the secret address in iCal format.
        </li>
        <li>
          In Pushover, copy the user key from the dashboard. Create an
          application and copy its API token.
        </li>
        <li>
          Set each missing name on the container app as a secret reference.
          README.md, under Calendar alerts, has the commands.
        </li>
      </Box>
    </Stack>
  );
}
