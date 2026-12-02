import type { Page } from "@playwright/test";

/** One run of text inside a button, and its contrast with what is behind it. */
export interface Measured {
  button: string;
  text: string;
  /** Pressed, picked, or the open tab. */
  selected: boolean;
  disabled: boolean;
  color: string;
  background: string;
  ratio: number;
}

/**
 * The contrast of the text in every button on the page, as painted: the
 * text color composited over each ancestor's background color, with each
 * ancestor's opacity applied as a group, as the browser paints it. A
 * disabled button counts. It still has to be read to know what it is for.
 * Another selector measures other controls the same way: a toggle, a tab,
 * a chip.
 */
export function buttonContrast(
  page: Page,
  selector = 'button, [role="button"]',
): Promise<Measured[]> {
  return page.evaluate((selector) => {
    type Rgba = [number, number, number, number];
    const canvas = document.createElement("canvas");
    canvas.width = 1;
    canvas.height = 1;
    const context = canvas.getContext("2d", { willReadFrequently: true });
    if (!context) throw new Error("no 2d canvas");
    // The browser parses the color, whatever syntax the style uses.
    const parse = (css: string): Rgba => {
      context.clearRect(0, 0, 1, 1);
      context.fillStyle = "#000";
      context.fillStyle = css;
      context.fillRect(0, 0, 1, 1);
      const [r, g, b, a] = context.getImageData(0, 0, 1, 1).data;
      return [r, g, b, a / 255];
    };
    const over = (top: Rgba, under: Rgba): Rgba => {
      const a = top[3];
      return [
        top[0] * a + under[0] * (1 - a),
        top[1] * a + under[1] * (1 - a),
        top[2] * a + under[2] * (1 - a),
        1,
      ];
    };
    const mix = (a: Rgba, b: Rgba, t: number): Rgba => [
      a[0] * (1 - t) + b[0] * t,
      a[1] * (1 - t) + b[1] * t,
      a[2] * (1 - t) + b[2] * t,
      1,
    ];
    const luminance = (c: Rgba) => {
      const [r, g, b] = c.slice(0, 3).map((v) => {
        const s = v / 255;
        return s <= 0.04045 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4;
      });
      return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    };
    const ratio = (a: Rgba, b: Rgba) => {
      const [hi, lo] = [luminance(a), luminance(b)].sort((x, y) => y - x);
      return (hi + 0.05) / (lo + 0.05);
    };
    const show = (c: Rgba) =>
      `rgb(${c.slice(0, 3).map(Math.round).join(", ")})`;

    // The canvas color is what shows through a page with no background.
    const canvasColour = parse(
      getComputedStyle(document.documentElement).backgroundColor,
    );
    const ground: Rgba =
      canvasColour[3] === 0 ? [255, 255, 255, 1] : canvasColour;

    /** Each color stop of a gradient background, or none. */
    const stops = (image: string): Rgba[] =>
      image === "none"
        ? []
        : (image.match(/(rgba?|color)\([^()]*\)|transparent/g) ?? []).map(
            parse,
          );

    /**
     * The pixel under the text and the pixel of the text, painted root
     * first, and the lowest contrast of the two. Where an ancestor has a
     * gradient, every stop is tried in turn: the disabled Save button once
     * kept its light gradient under faint white text.
     */
    const paint = (
      element: Element,
    ): { back: Rgba; fore: Rgba; ratio: number } => {
      const chain: Element[] = [];
      for (let node: Element | null = element; node; node = node.parentElement)
        chain.unshift(node);
      const styles = chain.map((node) => getComputedStyle(node));
      const text = parse(styles[styles.length - 1].color);
      const choices = styles.map((style) => [
        null,
        ...stops(style.backgroundImage),
      ]);
      const render = (
        index: number,
        under: Rgba,
        withText: boolean,
        picks: (Rgba | null)[],
      ): Rgba => {
        if (index === chain.length) return withText ? over(text, under) : under;
        const style = styles[index];
        let layer = over(parse(style.backgroundColor), under);
        const pick = picks[index];
        if (pick) layer = over(pick, layer);
        const inside = render(index + 1, layer, withText, picks);
        return mix(under, inside, Number(style.opacity));
      };
      // Every combination of one stop (or none) per gradient ancestor.
      let combos: (Rgba | null)[][] = [[]];
      for (const options of choices) {
        const next: (Rgba | null)[][] = [];
        for (const combo of combos)
          for (const option of options.length > 1 ? options.slice(1) : options)
            next.push([...combo, option]);
        combos = next.slice(0, 256);
      }
      let worst = {
        back: ground,
        fore: ground,
        ratio: Number.POSITIVE_INFINITY,
      };
      for (const picks of combos) {
        const back = render(0, ground, false, picks);
        const fore = render(0, ground, true, picks);
        const r = ratio(fore, back);
        if (r < worst.ratio) worst = { back, fore, ratio: r };
      }
      return worst;
    };

    const found: Measured[] = [];
    for (const button of Array.from(
      document.querySelectorAll<HTMLElement>(selector),
    )) {
      const box = button.getBoundingClientRect();
      if (box.width === 0 || box.height === 0) continue;
      const name =
        button.getAttribute("aria-label") ??
        // biome-ignore lint/performance/useDomNodeTextContent: a button's visible name is its rendered text.
        button.innerText.trim();
      const walker = document.createTreeWalker(button, NodeFilter.SHOW_TEXT);
      const seen = new Set<Element>();
      for (let node = walker.nextNode(); node; node = walker.nextNode()) {
        const holder = node.parentElement;
        if (!holder || seen.has(holder) || !node.textContent?.trim()) continue;
        seen.add(holder);
        const { back, fore, ratio: measured } = paint(holder);
        found.push({
          button: name,
          text: node.textContent.trim(),
          selected:
            button.getAttribute("aria-pressed") === "true" ||
            button.getAttribute("aria-selected") === "true" ||
            button.classList.contains("Mui-selected"),
          disabled:
            button.matches(":disabled") ||
            button.getAttribute("aria-disabled") === "true" ||
            button.classList.contains("Mui-disabled"),
          color: show(fore),
          background: show(back),
          ratio: Math.round(measured * 100) / 100,
        });
      }
    }
    return found;
  }, selector);
}
