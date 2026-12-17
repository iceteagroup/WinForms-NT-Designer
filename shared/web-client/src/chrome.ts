// The designer's chrome (Phase 5.4): Visual Studio's light and dark themes, the toolbar's overflow, the rulers and the
// selection status. Pure functions here; the DOM wiring is in main.ts.

import type { ThemeKind } from "../../protocol-ts/src/protocol.generated";
import type { Box, GlyphColors } from "./glyphs";

/** The theme selector's choices: Auto follows the IDE (the host passes it) or, standalone, the operating system. */
export type ThemeChoice = "auto" | "light" | "dark";

/** The theme to use for a choice, given what Auto would follow. */
export function resolveTheme(choice: ThemeChoice, auto: ThemeKind): ThemeKind {
  return choice === "auto" ? auto : choice;
}

/** Glyph colors per theme (light ones, and the same roles inverted for dark). */
export function glyphColorsFor(theme: ThemeKind): GlyphColors {
  return theme === "light" ? { border: "#3c3c3c", handleFill: "#ffffff", handleStroke: "#1e1e1e" } : { border: "#c8c8c8", handleFill: "#1e1e1e", handleStroke: "#ffffff" };
}

/**
 * How many toolbar items fit, in order, in <c>available</c> pixels. When not all fit, the overflow button takes
 * <c>overflowWidth</c> of the space and the rest go into its menu.
 */
export function fittingItems(widths: readonly number[], available: number, overflowWidth: number): number {
  const total = widths.reduce((a, b) => a + b, 0);
  if (total <= available) {
    return widths.length;
  }

  let used = overflowWidth;
  let count = 0;
  for (const w of widths) {
    if (used + w > available) {
      break;
    }

    used += w;
    count++;
  }

  return count;
}

/** The selection status, as the WPF NT and MAUI NT designers write it: name (type), location and size in design units, or how many controls are selected. */
export function selectionStatus(ids: readonly string[], bounds: Box | null, typeName?: string): string {
  if (ids.length > 1) {
    return `${ids.length} controls selected`;
  }

  if (ids.length === 0 || bounds === null) {
    return "";
  }

  const what = typeName ? `${ids[0]} (${typeName})` : ids[0];
  return `${what} X ${Math.round(bounds.x)} Y ${Math.round(bounds.y)} W ${Math.round(bounds.width)} H ${Math.round(bounds.height)}`;
}

/**
 * What a screen reader hears of the surface's selection: its name, or how many are selected. Not the bounds,
 * which change at every step of a drag and would be read out each time.
 */
export function selectionAnnouncement(ids: readonly string[]): string {
  return ids.length === 0 ? "Nothing selected" : ids.length === 1 ? `${ids[0]} selected` : `${ids.length} controls selected`;
}

/** The union of boxes, or null for none. */
export function unionOf(boxes: readonly Box[]): Box | null {
  if (boxes.length === 0) {
    return null;
  }

  const left = Math.min(...boxes.map((b) => b.x));
  const top = Math.min(...boxes.map((b) => b.y));
  const right = Math.max(...boxes.map((b) => b.x + b.width));
  const bottom = Math.max(...boxes.map((b) => b.y + b.height));
  return { x: left, y: top, width: right - left, height: bottom - top };
}

export interface Tick {
  /** Position along the ruler, in CSS pixels. */
  at: number;
  /** Tick length as a fraction of the ruler's thickness. */
  length: number;
  /** The label (design units) on major ticks. */
  label?: string;
}

/**
 * The ticks of a ruler <c>length</c> CSS pixels long: design units from the surface's origin (the root's top-left
 * corner), scaled by the zoom. Ticks every 10 units, longer every 50, labeled every 100; the steps double while ticks
 * would be closer than 5 pixels, so labels stay readable at every zoom.
 */
export function rulerTicks(length: number, zoom = 1, scroll = 0): Tick[] {
  let step = 10;
  while (step * zoom < 5) {
    step *= 2;
  }

  const ticks: Tick[] = [];
  const first = Math.ceil(scroll / zoom / step) * step;
  for (let unit = first; (unit * zoom) - scroll <= length; unit += step) {
    const at = unit * zoom - scroll;
    const major = unit % (step * 10) === 0;
    ticks.push(major ? { at, length: 1, label: String(unit) } : { at, length: unit % (step * 5) === 0 ? 0.5 : 0.25 });
  }

  return ticks;
}

/** Ruler colors per theme (Visual Studio's tool window background, text and accent). */
export interface RulerColors {
  background: string;
  tick: string;
  highlight: string;
  edge: string;
}

export function rulerColorsFor(theme: ThemeKind): RulerColors {
  return theme === "light"
    ? { background: "#f5f5f5", tick: "#6d6d6d", highlight: "rgba(0, 122, 204, 0.18)", edge: "#007acc" }
    : { background: "#2d2d30", tick: "#9d9d9d", highlight: "rgba(51, 153, 255, 0.25)", edge: "#3399ff" };
}

/** The subset of a 2D context a ruler needs (a fake in tests). */
export interface RulerCanvas {
  setTransform(a: number, b: number, c: number, d: number, e: number, f: number): void;
  fillRect(x: number, y: number, w: number, h: number): void;
  fillText(text: string, x: number, y: number): void;
  fillStyle: string | CanvasGradient | CanvasPattern;
  font: string;
}

/**
 * Draws a ruler <c>length</c> x <c>thickness</c> CSS pixels: the highlighted extent (start and size along the ruler,
 * CSS pixels) with its two edges, then the ticks and labels.
 */
export function paintRuler(ctx: RulerCanvas, horizontal: boolean, length: number, thickness: number, dpr: number, colors: RulerColors, highlight: { start: number; size: number } | null, zoom = 1, scroll = 0): void {
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.fillStyle = colors.background;
  ctx.fillRect(0, 0, horizontal ? length : thickness, horizontal ? thickness : length);
  if (highlight) {
    const along = (start: number, size: number) => (horizontal ? ctx.fillRect(start, 0, size, thickness) : ctx.fillRect(0, start, thickness, size));
    ctx.fillStyle = colors.highlight;
    along(highlight.start, highlight.size);
    ctx.fillStyle = colors.edge;
    along(Math.round(highlight.start), 1);
    along(Math.round(highlight.start + highlight.size) - 1, 1);
  }

  ctx.fillStyle = colors.tick;
  ctx.font = "9px system-ui, sans-serif";
  for (const tick of rulerTicks(length, zoom, scroll)) {
    const size = Math.round(thickness * tick.length);
    if (horizontal) {
      ctx.fillRect(Math.round(tick.at), thickness - size, 1, size);
      if (tick.label) ctx.fillText(tick.label, Math.round(tick.at) + 2, 9);
    } else {
      ctx.fillRect(thickness - size, Math.round(tick.at), size, 1);
      if (tick.label) ctx.fillText(tick.label, 1, Math.round(tick.at) + 10);
    }
  }
}
