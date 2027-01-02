// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from "vitest";
import { afterPress, LONGEST_PRESS_MS } from "../press";

const send = (target: Element, type: string) =>
  target.dispatchEvent(new Event(type, { bubbles: true }));

/** Whether a read that asks now is still waiting. */
async function waits(): Promise<boolean> {
  let done = false;
  void afterPress().then(() => {
    done = true;
  });
  await vi.advanceTimersByTimeAsync(0);
  return !done;
}

describe("afterPress", () => {
  afterEach(() => {
    vi.useRealTimers();
    document.body.innerHTML = "";
  });

  it("holds a read while a button is pressed, and lets it go after the click", async () => {
    vi.useFakeTimers();
    document.body.innerHTML = "<button><span>Save</span></button>";
    const inside = document.querySelector("span") as Element;
    expect(await waits()).toBe(false);

    send(inside, "pointerdown");
    const order: string[] = [];
    const read = afterPress().then(() => order.push("data"));
    await vi.advanceTimersByTimeAsync(500);
    expect(order).toEqual([]);

    send(inside, "pointerup");
    order.push("click");
    await vi.advanceTimersByTimeAsync(0);
    await read;
    expect(order).toEqual(["click", "data"]);
    expect(await waits()).toBe(false);
  });

  it("does not hold a read while a slider is dragged or a field is pressed", async () => {
    vi.useFakeTimers();
    document.body.innerHTML = '<span role="slider"></span><input />';
    for (const target of document.body.children) {
      send(target, "pointerdown");
      expect(await waits()).toBe(false);
    }
  });

  it("lets go when the browser takes the press over, and when no release is heard", async () => {
    vi.useFakeTimers();
    document.body.innerHTML = "<button>Save</button>";
    const button = document.querySelector("button") as Element;
    send(button, "pointerdown");
    send(button, "pointercancel");
    expect(await waits()).toBe(false);

    send(button, "pointerdown");
    expect(await waits()).toBe(true);
    // The fake clock runs a timer set during a tick 1 ms later.
    await vi.advanceTimersByTimeAsync(LONGEST_PRESS_MS + 1);
    expect(await waits()).toBe(false);
  });
});
