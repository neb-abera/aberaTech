/**
 * WCAG contrast for tests that hold the theme's colors to a floor. One
 * calculator, used by every unit test that measures a color pair.
 * e2e/contrast.ts measures the pages as painted, in a browser.
 */

/** `hsl(h, s%, l%)`, `hsla(...)` or `rgba(r, g, b, a)` to [r, g, b, a], 0..1. */
export const parse = (color: string): [number, number, number, number] => {
  const rgba = color.match(
    /rgba?\(\s*([\d.]+)[,\s]+([\d.]+)[,\s]+([\d.]+)(?:[,/\s]+([\d.]+))?\s*\)/,
  );
  if (rgba) {
    const [r, g, b] = [rgba[1], rgba[2], rgba[3]].map((n) => Number(n) / 255);
    return [r, g, b, rgba[4] === undefined ? 1 : Number(rgba[4])];
  }
  const hsl = color.match(
    /hsla?\(\s*([\d.]+)[,\s]+([\d.]+)%[,\s]+([\d.]+)%(?:[,/\s]+([\d.]+))?\s*\)/,
  );
  if (!hsl) throw new Error(`contrast test cannot read the color ${color}`);
  const [h, s, l] = [
    Number(hsl[1]) / 360,
    Number(hsl[2]) / 100,
    Number(hsl[3]) / 100,
  ];
  const alpha = hsl[4] === undefined ? 1 : Number(hsl[4]);
  if (s === 0) return [l, l, l, alpha];
  const q = l < 0.5 ? l * (1 + s) : l + s - l * s;
  const p = 2 * l - q;
  const channel = (t: number) => {
    const u = (t + 1) % 1;
    if (u < 1 / 6) return p + (q - p) * 6 * u;
    if (u < 1 / 2) return q;
    if (u < 2 / 3) return p + (q - p) * (2 / 3 - u) * 6;
    return p;
  };
  return [channel(h + 1 / 3), channel(h), channel(h - 1 / 3), alpha];
};

/** A translucent foreground is what the eye sees: composite it on the page. */
export const flatten = (fg: string, bg: string) => {
  const [fr, fg_, fb, a] = parse(fg);
  const [br, bg_, bb] = parse(bg);
  return [
    fr * a + br * (1 - a),
    fg_ * a + bg_ * (1 - a),
    fb * a + bb * (1 - a),
  ];
};

const luminance = ([r, g, b]: number[]) => {
  const lin = (c: number) =>
    c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
  return 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b);
};

export const contrast = (fg: string, bg: string) => {
  const a = luminance(flatten(fg, bg));
  const b = luminance(parse(bg).slice(0, 3));
  const [hi, lo] = a > b ? [a, b] : [b, a];
  return (hi + 0.05) / (lo + 0.05);
};
