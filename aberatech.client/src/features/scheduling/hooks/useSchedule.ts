import { useCallback, useEffect, useRef, useState } from "react";
import { requestJson } from "../../../site/earlyRequest";
import { scheduleStateUrl } from "../../../site/firstRequests";
import { browserHeaders } from "../core/browser";
import { viewerZone } from "../core/format";
import { currentLinkKey, linkHeaders } from "../core/link";
import type {
  BookingConfirmation,
  MyPlace,
  ScheduleState,
} from "../core/types";

/**
 * How often the page asks where the queue has got to.
 *
 * Polling rather than a websocket, deliberately. Twenty-eight people on a
 * fifteen second interval is under two requests a second, which is nothing,
 * and it keeps the server stateless: the moment live updates are pushed, a
 * second container app replica needs a Redis backplane to agree with the first.
 * That is a real recurring cost to buy an improvement nobody can perceive here.
 */
const PollMs = 15_000;

/** The page's first question, which the head asks first with the viewer's zone (site/earlyRequest.ts). */
export { scheduleStateUrl };

/**
 * Where this browser remembers its place in the line.
 *
 * The entry id is a v4 GUID and acts as the capability to read and cancel that
 * one entry, so it stays in this browser and is never put in a URL, where it
 * would leak through history, bookmarks and referer headers.
 */
const StorageKey = "aberatech.scheduling.entry";

interface Schedule {
  state: ScheduleState | null;
  place: MyPlace | null;
  /** This browser holds a place in line, whether or not it has been read yet. */
  joined: boolean;
  /** The queue closed while this visitor was waiting in it. */
  closedOnMe: boolean;
  error: string | null;
  /** The last refresh failed and the page shows what it had. */
  stale: boolean;
  loading: boolean;
  join: (
    name: string,
    phone: string,
    smsConsent: boolean,
  ) => Promise<string | null>;
  leave: () => Promise<string | null>;
  book: (
    startsAt: string,
    name: string,
    phone: string,
    smsConsent: boolean,
    email: string,
  ) => Promise<{ error: string | null }>;
  booking: BookedTime | null;
  selectDate: (date: string) => void;
}

/** Said when a request never reached the server: a phone between towers, or Wi-Fi gone. */
const Offline =
  "Could not reach the site. Check your connection and try again.";

/** A confirmed booking, with what the visitor asked to be sent. */
export interface BookedTime extends BookingConfirmation {
  email: string;
  texted: boolean;
}

export function useSchedule(): Schedule {
  const [state, setState] = useState<ScheduleState | null>(null);
  const [place, setPlace] = useState<MyPlace | null>(null);
  const [joined, setJoined] = useState(false);
  const [closedOnMe, setClosedOnMe] = useState(false);
  // The place as last read. The poll that finds it gone needs to know whether
  // the visitor was still waiting.
  const lastPlace = useRef<MyPlace | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [stale, setStale] = useState(false);
  // Once the page has shown a schedule, a failed poll keeps it. Replacing the
  // page with an error threw away a half-filled booking form on every dropped
  // connection, and on every 429 from a room sharing one address.
  const loaded = useRef(false);
  const [booking, setBooking] = useState<BookedTime | null>(null);
  // The booking link this visitor came with. Read once, after the first
  // render, because the server renderer has no address to read.
  const linkKey = useRef<string | null | undefined>(undefined);
  const [loading, setLoading] = useState(true);
  // Guarded for the server renderer, which has no localStorage: the page is
  // rendered in Node by tools/render-copy.mjs so the prose gate can read its
  // copy, and an unguarded read threw there and rendered the error boundary
  // instead of the page.
  const entryId = useRef<string | null>(
    typeof localStorage === "undefined"
      ? null
      : localStorage.getItem(StorageKey),
  );

  // Which day's times to fetch. Null lets the server pick the first day with
  // anything free, so the page opens on a day worth looking at.
  const [date, setDate] = useState<string | null>(null);

  const refresh = useCallback(
    async (signal?: AbortSignal) => {
      try {
        const query = new URLSearchParams({ zone: viewerZone() });
        if (date !== null) query.set("date", date);

        if (linkKey.current === undefined) linkKey.current = currentLinkKey();
        const url = `${scheduleStateUrl}?${query}`;

        // The head's early request carries no link, so a visitor with one
        // asks again with it.
        const response = linkKey.current
          ? await fetch(url, {
              credentials: "same-origin",
              headers: {
                Accept: "application/json",
                ...linkHeaders(linkKey.current),
              },
              signal,
            })
          : await requestJson(url, signal);
        if (!response.ok)
          throw new Error(`The schedule is unavailable (${response.status}).`);
        setState((await response.json()) as ScheduleState);
        loaded.current = true;
        setError(null);
        setStale(false);

        if (entryId.current) {
          const mine = await fetch(`/api/scheduling/queue/${entryId.current}`, {
            signal,
          });
          if (mine.ok) {
            lastPlace.current = (await mine.json()) as MyPlace;
            setPlace(lastPlace.current);
            setJoined(true);
          } else if (mine.status === 404) {
            // The session was cleared or the entry removed. Forget it rather than
            // showing a place in a queue that no longer exists. Somebody who was
            // waiting is told, because one without texts hears it nowhere else.
            setClosedOnMe(lastPlace.current?.state === "Waiting");
            localStorage.removeItem(StorageKey);
            entryId.current = null;
            lastPlace.current = null;
            setPlace(null);
            setJoined(false);
          } else {
            // The place still stands and could not be read: a 429 from a room
            // sharing one address, or a server error. Offering the form here
            // had people join twice.
            setJoined(true);
            setStale(true);
          }
        }
      } catch (caught) {
        if ((caught as Error).name !== "AbortError") {
          // fetch throws a TypeError when no answer came, and its message is
          // the browser's own: "Failed to fetch", or "Load failed" in Safari.
          if (loaded.current) setStale(true);
          else
            setError(
              caught instanceof TypeError ? Offline : (caught as Error).message,
            );
        }
      } finally {
        setLoading(false);
      }
    },
    [date],
  );

  useEffect(() => {
    const controller = new AbortController();
    void refresh(controller.signal);

    const timer = setInterval(() => void refresh(controller.signal), PollMs);

    return () => {
      controller.abort();
      clearInterval(timer);
    };
  }, [refresh]);

  const join = useCallback(
    async (name: string, phone: string, smsConsent: boolean) => {
      let response: Response;
      try {
        response = await fetch("/api/scheduling/queue", {
          method: "POST",
          headers: { "Content-Type": "application/json", ...browserHeaders() },
          body: JSON.stringify({
            name,
            phone,
            zoneId: viewerZone(),
            smsConsent,
          }),
        });
      } catch {
        return Offline;
      }

      if (response.status === 429) {
        return "Too many attempts. Please wait a minute and try again.";
      }

      if (!response.ok) {
        const body = (await response.json().catch(() => null)) as {
          error?: string;
        } | null;
        return body?.error ?? "Could not join the queue.";
      }

      const { id } = (await response.json()) as { id: string };
      localStorage.setItem(StorageKey, id);
      entryId.current = id;
      setJoined(true);
      setClosedOnMe(false);
      await refresh();
      return null;
    },
    [refresh],
  );

  const leave = useCallback(async () => {
    if (!entryId.current) return null;

    // The place is forgotten only once the server has let it go. Forgetting
    // it on a failed request told the visitor they had left while they were
    // still in line.
    try {
      const response = await fetch(`/api/scheduling/queue/${entryId.current}`, {
        method: "DELETE",
        headers: browserHeaders(),
      });
      if (response.status === 429) {
        return "Too many attempts. Please wait a minute and try again.";
      }
      if (!response.ok && response.status !== 404) {
        return "Could not leave the queue. Please try again.";
      }
    } catch {
      return Offline;
    }
    localStorage.removeItem(StorageKey);
    entryId.current = null;
    lastPlace.current = null;
    setPlace(null);
    setJoined(false);
    await refresh();
    return null;
  }, [refresh]);

  const book = useCallback(
    async (
      startsAt: string,
      name: string,
      phone: string,
      smsConsent: boolean,
      email: string,
    ) => {
      let response: Response;
      try {
        response = await fetch("/api/scheduling/book", {
          method: "POST",
          headers: {
            "Content-Type": "application/json",
            ...browserHeaders(),
            ...linkHeaders(linkKey.current ?? null),
          },
          body: JSON.stringify({
            startsAt,
            name,
            phone,
            zoneId: viewerZone(),
            smsConsent,
            email,
          }),
        });
      } catch {
        return { error: Offline };
      }

      if (response.status === 429) {
        return {
          error: "Too many attempts. Please wait a minute and try again.",
        };
      }

      if (!response.ok) {
        const body = (await response.json().catch(() => null)) as {
          error?: string;
        } | null;
        // A 409 here is the database refusing a double booking, which is a
        // normal outcome of two people picking the same time, not a fault.
        await refresh();
        return { error: body?.error ?? "Could not book that time." };
      }

      const confirmed = (await response.json()) as BookingConfirmation;
      setBooking({
        ...confirmed,
        email,
        texted: confirmed.texted ?? smsConsent,
      });
      await refresh();
      return { error: null };
    },
    [refresh],
  );

  const selectDate = useCallback((next: string) => setDate(next), []);

  return {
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
  };
}
