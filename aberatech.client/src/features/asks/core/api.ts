/**
 * The Needs Neb queue, from the page's side: the open asks, and Done,
 * Delay, Seen, and Skip, the alarm app's own options.
 *
 * A 401 or 403 is the answer "you are a visitor", and the page shows the
 * sign-in button on it. A deployment without alerts answers the SPA shell,
 * which is read the same way.
 */

import { requestJson } from "../../../site/earlyRequest";
import { asksUrl } from "../../../site/firstRequests";

export { asksUrl };

/** One thing a Claude session needs the owner to do. */
export interface Ask {
  id: string;
  session: string;
  sessionId: string | null;
  machine: string;
  action: string;
  link: string | null;
  createdAt: string;
  expiresAt: string;
  /** "open", "seen" (he will do it later, no more alerts), or "delayed". */
  state?: "open" | "seen" | "delayed";
  seenAt?: string | null;
  /** When a delayed ask alerts again. */
  delayedUntil?: string | null;
}

export type AsksView =
  | { status: "visitor" }
  | { status: "owner"; asks: Ask[] }
  | { status: "error" };

export async function fetchAsks(signal?: AbortSignal): Promise<AsksView> {
  try {
    const response = await requestJson(asksUrl, signal);
    if (response.status === 401 || response.status === 403)
      return { status: "visitor" };
    if (!response.ok) return { status: "error" };
    if (!response.headers.get("content-type")?.includes("application/json"))
      return { status: "visitor" };
    const body = (await response.json()) as { asks?: Ask[] };
    return { status: "owner", asks: body.asks ?? [] };
  } catch {
    return { status: "error" };
  }
}

/** Marks one ask done. True when the server cleared it or it was already gone. */
export async function clearAsk(id: string): Promise<boolean> {
  try {
    const response = await fetch(`${asksUrl}/${encodeURIComponent(id)}`, {
      method: "DELETE",
      credentials: "same-origin",
    });
    return response.ok || response.status === 404;
  } catch {
    return false;
  }
}

async function post(id: string, verb: string, body?: object): Promise<boolean> {
  try {
    const response = await fetch(
      `${asksUrl}/${encodeURIComponent(id)}/${verb}`,
      {
        method: "POST",
        credentials: "same-origin",
        headers: body ? { "Content-Type": "application/json" } : undefined,
        body: body ? JSON.stringify(body) : undefined,
      },
    );
    return response.ok;
  } catch {
    return false;
  }
}

/** Seen: it stays listed for a day and sends no more alerts. */
export const seeAsk = (id: string) => post(id, "seen");

/** Delay: one alert again at `until`, within the next 24 hours. */
export const delayAsk = (id: string, until: Date) =>
  post(id, "delay", { until: until.toISOString() });

/** Skip: he will not do it. A reason, sent now or after, reaches the session. */
export const skipAsk = (id: string, reason?: string) =>
  post(id, "skip", { reason: reason?.trim() || null });

/** One Delay choice: its label and the time it alerts again. */
export interface DelayChoice {
  label: string;
  until: Date;
}

/**
 * Reminders' snooze choices, each with its exact time: in 1 hour, this
 * evening at 18:00 while that is over an hour away, and the next 08:00.
 */
export function delayChoices(now: Date): DelayChoice[] {
  const at = (days: number, hour: number) => {
    const d = new Date(now);
    d.setDate(d.getDate() + days);
    d.setHours(hour, 0, 0, 0);
    return d;
  };
  const choices: DelayChoice[] = [
    { label: "In 1 hour", until: new Date(now.getTime() + 3600000) },
  ];
  const evening = at(0, 18);
  if (evening.getTime() - now.getTime() > 3600000)
    choices.push({ label: "This evening", until: evening });
  const morning = now.getHours() < 8 ? at(0, 8) : at(1, 8);
  choices.push({
    label: now.getHours() < 8 ? "This morning" : "Tomorrow morning",
    until: morning,
  });
  return choices;
}

/** "18:00": a time of day on his clock. */
export function clock(iso: string | Date): string {
  const d = typeof iso === "string" ? new Date(iso) : iso;
  return d.toLocaleTimeString([], {
    hour: "2-digit",
    minute: "2-digit",
    hourCycle: "h23",
  });
}

/** "now", "4 min", "2 h 5 min": how long ago an ask was posted. */
export function age(from: string, now: number): string {
  const minutes = Math.max(0, Math.floor((now - Date.parse(from)) / 60000));
  if (minutes < 1) return "now";
  if (minutes < 60) return `${minutes} min`;
  const hours = Math.floor(minutes / 60);
  const rest = minutes % 60;
  return rest === 0 ? `${hours} h` : `${hours} h ${rest} min`;
}
