/**
 * WCAG 2.2 contrast ratios of the design tokens, computed from their `oklch()` values in src/app/index.css. Used by
 * the token contrast test (src/shared/theme/tokens.test.ts); the Storybook axe checks measure the rendered colors in a
 * real browser as well.
 */

/** The CSS custom properties declared in one rule block (`:root { ... }` or `.dark { ... }`), by name. */
export type TokenMap = ReadonlyMap<string, string>;

/** Reads the `--name: value;` declarations of the first rule block whose selector is exactly `selector`. */
export function readTokens(css: string, selector: string): TokenMap {
  const escaped = selector.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
  const block = new RegExp(`(?:^|\\n)${escaped}\\s*\\{([^}]*)\\}`).exec(css);
  if (block?.[1] === undefined) {
    throw new Error(`No "${selector} { ... }" block in the stylesheet.`);
  }
  const tokens = new Map<string, string>();
  for (const match of block[1].matchAll(/--([\w-]+)\s*:\s*([^;]+);/g)) {
    const [, name, value] = match;
    if (name !== undefined && value !== undefined) {
      tokens.set(name, value.trim());
    }
  }
  return tokens;
}

/** Linear-light sRGB channels, each 0..1. */
type LinearRgb = readonly [number, number, number];

/** Converts an opaque `oklch(L C H)` color (L as 0..1 or a percentage) to linear sRGB, clamped to the sRGB gamut. */
export function oklchToLinearRgb(value: string): LinearRgb {
  const match =
    /^oklch\(\s*([\d.]+)(%?)\s+([\d.]+)\s+([\d.]+)(?:deg)?\s*\)$/.exec(value);
  if (match === null) {
    throw new Error(
      `"${value}" is not an opaque oklch(L C H) color; contrast-checked tokens must be one.`,
    );
  }
  const [, l, percent, c, h] = match;
  const lightness = Number(l) / (percent === "%" ? 100 : 1);
  const chroma = Number(c);
  const hue = (Number(h) * Math.PI) / 180;
  const a = chroma * Math.cos(hue);
  const b = chroma * Math.sin(hue);

  // OKLab -> LMS -> linear sRGB (https://bottosson.github.io/posts/oklab/).
  const lms1 = (lightness + 0.3963377774 * a + 0.2158037573 * b) ** 3;
  const lms2 = (lightness - 0.1055613458 * a - 0.0638541728 * b) ** 3;
  const lms3 = (lightness - 0.0894841775 * a - 1.291485548 * b) ** 3;
  const clamp = (channel: number) => Math.min(1, Math.max(0, channel));
  return [
    clamp(4.0767416621 * lms1 - 3.3077115913 * lms2 + 0.2309699292 * lms3),
    clamp(-1.2684380046 * lms1 + 2.6097574011 * lms2 - 0.3413193965 * lms3),
    clamp(-0.0041960863 * lms1 - 0.7034186147 * lms2 + 1.707614701 * lms3),
  ];
}

/** WCAG relative luminance of a linear sRGB color. */
function relativeLuminance([r, g, b]: LinearRgb): number {
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

/** The WCAG contrast ratio (1..21) of two opaque `oklch()` colors. */
export function contrastRatio(first: string, second: string): number {
  const l1 = relativeLuminance(oklchToLinearRgb(first));
  const l2 = relativeLuminance(oklchToLinearRgb(second));
  return (Math.max(l1, l2) + 0.05) / (Math.min(l1, l2) + 0.05);
}
