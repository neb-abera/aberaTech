/**
 * An id this browser sends with each booking, join, and leave, so the server
 * can hold one browser to a few a minute while a room of people shares one
 * Wi-Fi address (PublicWriteLimits.cs). The server counts it for a minute and
 * stores it nowhere.
 */
export const browserHeader = "X-Schedule-Browser";

const storageKey = "aberatech.scheduling.browser";

export function browserHeaders(): Record<string, string> {
  let id = localStorage.getItem(storageKey);
  if (!id) {
    // randomUUID exists only on https, and the test copies run on http.
    id = Array.from(crypto.getRandomValues(new Uint8Array(16)), (byte) =>
      byte.toString(16).padStart(2, "0"),
    ).join("");
    localStorage.setItem(storageKey, id);
  }
  return { [browserHeader]: id };
}
