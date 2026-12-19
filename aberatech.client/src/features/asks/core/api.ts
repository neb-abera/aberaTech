/**
 * The Needs Neb queue, from the page's side: the open asks, and Done.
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

/** "now", "4 min", "2 h 5 min": how long ago an ask was posted. */
export function age(from: string, now: number): string {
  const minutes = Math.max(0, Math.floor((now - Date.parse(from)) / 60000));
  if (minutes < 1) return "now";
  if (minutes < 60) return `${minutes} min`;
  const hours = Math.floor(minutes / 60);
  const rest = minutes % 60;
  return rest === 0 ? `${hours} h` : `${hours} h ${rest} min`;
}
